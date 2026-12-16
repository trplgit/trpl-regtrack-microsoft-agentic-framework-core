/*===========================================================================
  RegTrack Insights - v2 (2026-12-16): closed items as the Detailed Report
  Object : dbo.usp_Insights_Dimension_EvidenceIntegrity
  Base   : sql/25 (what UAT runs)
  Needs  : 05_tvfInsightsScopedInstancesAllTypes_v1.sql, installed FIRST

  Change : 1. Counts all four statutory types. Internal stays out.
           2. Picks items by DUE date, like the Detailed Report. v1 used the
              closing date, which the Detailed Report cannot filter on.
           3. Review trail = a step recorded before the closing entry. v1
              counted rows, and RegTrack's automatic Open entry made nearly
              every closure pass (100% on UAT tenants 1285 and 5).

  Same as RegTrack: the closed total = Closed Timely + Closed Delayed +
  Approved + Not Complied + Not Applicable of the four Detailed Report runs.
  The trail split has no Detailed Report column.
  Also moves the Evidence part (10% weight) of the holistic report's score.

  Error block: unchanged (51175, 51176, 51178, 51040).
  Rollback   : re-run sql/25_dimension_evidence_integrity.sql
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER PROCEDURE dbo.usp_Insights_Dimension_EvidenceIntegrity
    @UserID INT, @CustomerID INT,
    @WindowStart DATETIME, @WindowEnd DATETIME,
    @AsOf DATETIME = NULL
AS
BEGIN
    SET NOCOUNT ON;

    IF @AsOf IS NULL SET @AsOf = SYSDATETIME();

    /*-- 0. PRE-FLIGHT --------------------------------------------------------*/
    IF NOT EXISTS (SELECT 1 FROM dbo.tvfInsightsScopePairs(@UserID, @CustomerID))
        THROW 51175, N'SCOPE DENIED - user has no authorised (branch, category) pairs for this tenant. Refusing to compute.', 1;

    /*-- Window is REQUIRED. Caller always resolves a picker choice to dates. */
    IF @WindowStart IS NULL OR @WindowEnd IS NULL
        THROW 51178, N'EVIDENCE INTEGRITY - @WindowStart and @WindowEnd are required (resolve the period-picker choice to a concrete date range before calling).', 1;
    IF @WindowEnd <= @WindowStart
        THROW 51178, N'EVIDENCE INTEGRITY - @WindowEnd must be strictly after @WindowStart.', 1;

    EXEC dbo.usp_Insights_AssertStatusCoverage;

    /*-- 1. SCOPED CLOSED SCHEDULES + their transaction-row count ------------
       [PERF] Tenant's schedules FIRST, then latest status via index seek.
       A closed schedule by definition has >= 1 transaction, so the APPLY is
       CROSS here (no never-touched case to preserve).                      */
    /*  [PERF - CORRECTED 2026-09-04] SCOPE FIRST via tvfInsightsScopedInstancesAllTypes,
        which already applies the full 2-D (branch x category) scope - so the
        ScopePairs join and its hint both disappear.

        Measured on a 7-branch tenant: deployed 28,518 ms, this 455 ms.
        Do NOT reintroduce INNER HASH JOIN - a join hint forces join ORDER for
        the whole statement, including inside the inlined TVF.                */
    IF OBJECT_ID('tempdb..#scoped') IS NOT NULL DROP TABLE #scoped;
    SELECT s.ComplianceInstanceID INTO #scoped
    FROM dbo.tvfInsightsScopedInstancesAllTypes(@UserID, @CustomerID) s;
    CREATE CLUSTERED INDEX IX_scoped ON #scoped (ComplianceInstanceID);

    IF OBJECT_ID('tempdb..#closed') IS NOT NULL DROP TABLE #closed;
    SELECT cso.ID AS ComplianceScheduleOnID,
           CASE WHEN st.HasEarlierStep = 1 THEN 'has_trail' ELSE 'single_row_only' END AS TrailBucket
    INTO #closed
    FROM #scoped sc
    JOIN ComplianceScheduleOn cso ON cso.ComplianceInstanceID = sc.ComplianceInstanceID
    CROSS APPLY (SELECT TOP 1 t.ID, t.StatusId, t.Dated FROM ComplianceTransaction t
                 WHERE t.ComplianceScheduleOnID = cso.ID
                 ORDER BY t.Dated DESC, t.ID DESC) lt
    JOIN dbo.vInsightsStatusCurrent d ON d.StatusId = lt.StatusId
    /*  [v2 2026-12-16] A review step is an entry BEFORE the closing one that is neither the
        automatic 'Open' entry RegTrack writes when it creates the due date (OverdueEligible = 1)
        nor a repeat of the closing status. v1 counted rows, so the Open entry alone made almost
        every closure look reviewed. */
    CROSS APPLY (SELECT CASE WHEN EXISTS (
                     SELECT 1 FROM ComplianceTransaction e
                     JOIN dbo.vInsightsStatusCurrent de ON de.StatusId = e.StatusId
                     WHERE e.ComplianceScheduleOnID = cso.ID
                       AND (e.Dated < lt.Dated OR (e.Dated = lt.Dated AND e.ID < lt.ID))
                       AND de.OverdueEligible = 0
                       AND e.StatusId <> lt.StatusId) THEN 1 ELSE 0 END AS HasEarlierStep) st
    WHERE cso.IsActive = 1 AND cso.IsUpcomingNotDeleted = 1
      AND d.ClosureClass IN ('completed', 'resolved_terminal')
      -- [v2 2026-12-16] by DUE date, as the Detailed Report filters (v1 used the closing date)
      AND cso.ScheduleOn >= @WindowStart AND cso.ScheduleOn < @WindowEnd;

    /*-- 2. THE 2 REAL BUCKET ROWS - always exactly 2, zero-filled ------------*/
    IF OBJECT_ID('tempdb..#rows') IS NOT NULL DROP TABLE #rows;
    SELECT b.TrailBucket, ISNULL(x.ScheduleCount, 0) AS ScheduleCount
    INTO #rows
    FROM (VALUES ('has_trail'), ('single_row_only')) AS b(TrailBucket)
    OUTER APPLY (
        SELECT COUNT(DISTINCT cl.ComplianceScheduleOnID) AS ScheduleCount
        FROM #closed cl WHERE cl.TrailBucket = b.TrailBucket
    ) x;

    /*-- 3. CONTROL TOTALS --------------------------------------------------*/
    DECLARE @sumOfRows INT = (SELECT SUM(ScheduleCount) FROM #rows);
    DECLARE @distinctClosedSchedules INT = (SELECT COUNT(DISTINCT ComplianceScheduleOnID) FROM #closed);

    IF @sumOfRows <> @distinctClosedSchedules
        THROW 51176, N'RECONCILIATION FAILED - trail-bucket rows do not sum to the distinct closed-schedule count. Refusing to emit.', 1;

    DECLARE @hasTrailCount INT = (SELECT ScheduleCount FROM #rows WHERE TrailBucket = 'has_trail');
    DECLARE @reviewTrailPct DECIMAL(5,1) = CASE WHEN @sumOfRows = 0 THEN NULL
                                                 ELSE CAST(100.0 * @hasTrailCount / @sumOfRows AS DECIMAL(5,1)) END;

    SELECT 'control_totals' AS ResultSet,
           @CustomerID AS CustomerID, @AsOf AS AsOfUtc,
           @sumOfRows AS SumOfRows, @distinctClosedSchedules AS DistinctClosedSchedules,
           @reviewTrailPct AS ClosuresWithReviewTrailPct,
           CAST(0 AS BIT) AS EvidenceInSql;

    /*-- 4. THE 2 REAL ROWS -----------------------------------------------*/
    SELECT 'rows' AS ResultSet, TrailBucket, ScheduleCount
    FROM #rows
    ORDER BY CASE TrailBucket WHEN 'has_trail' THEN 1 ELSE 2 END;

    /*-- 5. DETECTOR EMISSION POLICY --------------------------------------*/
    IF OBJECT_ID('tempdb..#detector') IS NOT NULL DROP TABLE #detector;
    CREATE TABLE #detector (
        Detector   VARCHAR(40) PRIMARY KEY,
        Eligible   INT,
        Flagged    INT,
        FlaggedPct DECIMAL(5,1),
        EmitMode   VARCHAR(12)
    );
    INSERT #detector (Detector, Eligible, Flagged)
    SELECT 'closures_missing_review_trail', @sumOfRows,
           (SELECT ScheduleCount FROM #rows WHERE TrailBucket = 'single_row_only');

    UPDATE #detector SET FlaggedPct = CASE WHEN Eligible = 0 THEN 0 ELSE 100.0 * Flagged / Eligible END;
    UPDATE #detector
       SET EmitMode = CASE WHEN Flagged = 0        THEN 'none'
                           WHEN Eligible <= 5      THEN 'individual'
                           WHEN FlaggedPct > 20.0  THEN 'aggregate'
                           ELSE 'individual' END;

    /*  [ADDED 2026-09-10] DETECTOR CONTRACT - fail at source.
        Flagged and Eligible MUST come from the same population. sql/05 once
        emitted 120 flagged of 99 eligible (121.2%) because a flag had no
        Instances > 0 guard; only the .NET layer caught it, three layers
        downstream. A percentage above 100 reaching a narrative writer is
        indefensible - the writer cannot tell it is impossible, and rendering
        it faithfully produces a false statement.
        Shared code 51040 across all dimensions: same failure class, and the
        message names the offending detector.                                 */
    IF EXISTS (SELECT 1 FROM #detector WHERE Flagged > Eligible)
        THROW 51040, N'DETECTOR CONTRACT VIOLATED - a detector flagged more rows than it declared eligible. Flagged and Eligible must come from the same population. Refusing to emit.', 1;

    SELECT 'detector_policy' AS ResultSet, * FROM #detector;

    /*-- 6. TYPED ASSERTIONS ----------------------------------------------*/
    IF OBJECT_ID('tempdb..#assert') IS NOT NULL DROP TABLE #assert;
    CREATE TABLE #assert (
        AssertionId     VARCHAR(20),
        Metric          VARCHAR(60),
        ScopeLabel      NVARCHAR(200),
        Value           DECIMAL(18,2),
        Rank_           INT NULL,
        OfN             INT NULL,
        ComparatorValue DECIMAL(18,2) NULL,
        VsComparatorPP  DECIMAL(9,2) NULL,
        Direction       VARCHAR(10) NULL,
        Caveat          NVARCHAR(200) NULL
    );

    IF @reviewTrailPct IS NOT NULL
    INSERT #assert
    SELECT 'A-REVIEWTRAIL', 'review_trail_pct', N'tenant', @reviewTrailPct, NULL, NULL, NULL, NULL, NULL,
           N'proxy for a recorded multi-step workflow, not for document evidence attached - evidence lives in blob storage, not this database';

    IF (SELECT EmitMode FROM #detector WHERE Detector = 'closures_missing_review_trail') = 'aggregate'
        INSERT #assert
        SELECT 'A-MISSING-AGG', 'closures_missing_review_trail', N'tenant',
               Flagged, NULL, Eligible, NULL, FlaggedPct, 'worse',
               N'closed in one step - no entry between creation and closure. Normal for checklists and for items a reviewer closes directly'
        FROM #detector WHERE Detector = 'closures_missing_review_trail';

    SELECT 'assertions' AS ResultSet, * FROM #assert;

    /*-- 7. FINDINGS --------------------------------------------------------*/
    IF OBJECT_ID('tempdb..#find') IS NOT NULL DROP TABLE #find;
    CREATE TABLE #find (
        FindingId VARCHAR(20), Severity VARCHAR(10),
        Headline NVARCHAR(300), AssertionIds VARCHAR(400),
        NarrativeGuard NVARCHAR(300) NULL
    );

    INSERT #find
    SELECT 'F-MISSING-AGG', 'medium',
           CONCAT(N'', CAST(Value AS INT), N' of ', OfN, N' closed schedule(s) (', VsComparatorPP,
                  N'%) were closed in a single step'),
           AssertionId,
           N'This measures recorded status steps only, never whether evidence was actually attached - evidence_in_sql is always false. Do not present as an evidence-attachment finding.'
    FROM #assert WHERE AssertionId = 'A-MISSING-AGG';

    SELECT 'findings' AS ResultSet, * FROM #find;

    /*-- 8. DATA-QUALITY NOTES ------------------------------------------------*/
    /*  [ADDED 2026-09-10, handoff] AppliesToMetric binds each declaration to the value it
        constrains, so the narrative layer can look it up instead of inferring it. Some caveats
        exist ONLY here - attached to no assertion and no finding. */
    SELECT 'data_quality' AS ResultSet, Issue,
           CASE Issue
                   WHEN 'zero_closed_schedules'                THEN 'ClosuresWithReviewTrailPct'
                   WHEN 'window'                               THEN 'ClosuresWithReviewTrailPct'
                   WHEN 'proxy_not_evidence'                   THEN 'ClosuresWithReviewTrailPct'
                   WHEN 'compliance_types'                     THEN 'SumOfRows'
                   WHEN 'closed_includes'                      THEN 'SumOfRows'
                   ELSE NULL END AS AppliesToMetric,
           Detail
    FROM (
        SELECT 'zero_closed_schedules' AS Issue,
               N'No completed or resolved schedules DUE IN THE SUPPLIED WINDOW - review-trail integrity cannot be assessed for this span.' AS Detail
        WHERE @sumOfRows = 0
        UNION ALL
        SELECT 'window',
               CONCAT(N'Review-trail rate computed over closed items whose DUE date falls in the caller-supplied window ',
                      CONVERT(VARCHAR(10), @WindowStart, 23), N' to ', CONVERT(VARCHAR(10), @WindowEnd, 23), N'.')
        UNION ALL
        SELECT 'compliance_types', N'Counts Statutory, Statutory Checklist, Event Based and Event Based Checklist compliances together, like the RegTrack dashboard. Internal is not included.'
        UNION ALL
        SELECT 'closed_includes',
               N'Closed means Closed Timely, Closed Delayed, Not Complied and Not Applicable, as finally set by the reviewer.'
        UNION ALL
        SELECT 'proxy_not_evidence',
               N'This measures whether a step (submitted, rejected, sent back) was recorded before the closing entry (a review-trail proxy), never whether supporting evidence was actually attached - document evidence lives in blob storage, not in this database. evidence_in_sql is always false.'
    ) q;

    DROP TABLE #scoped; DROP TABLE #closed; DROP TABLE #rows; DROP TABLE #detector; DROP TABLE #assert; DROP TABLE #find;
END
GO
IF CHARINDEX('[v2 2026-12-16]', OBJECT_DEFINITION(OBJECT_ID('dbo.usp_Insights_Dimension_EvidenceIntegrity'))) > 0
    PRINT 'OK - usp_Insights_Dimension_EvidenceIntegrity is installed in ' + DB_NAME() + '.';
ELSE
    RAISERROR('NOT INSTALLED - usp_Insights_Dimension_EvidenceIntegrity. Check the database (vitComplianceSystem) and that this login may alter it.', 16, 1);
GO
