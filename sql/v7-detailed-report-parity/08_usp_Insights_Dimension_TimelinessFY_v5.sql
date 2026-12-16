/*===========================================================================
  RegTrack Insights - v5 (2026-12-16): on-time rate equals the Detailed Report
  Object : dbo.usp_Insights_Dimension_TimelinessFY
  Base   : sql/v2/49 (v3, what UAT runs). v4 (sql/v6) was never installed.
  Needs  : 05_tvfInsightsScopedInstancesAllTypes_v1.sql, installed FIRST

  Change : 1. Counts all four statutory types, like the RegTrack dashboard.
              Internal stays out.
           2. Status 7 and 9 are both named 'Approved'. RegTrack decides them by
              date: StatusChangedOn on or before the due date = Closed Timely,
              later = Closed Delayed. v3 called 7 always on time. With no
              StatusChangedOn it is neither.
           3. Text: the period label shows the last day INCLUDED.

  Same as RegTrack: Closed Timely and Closed Delayed of the four Detailed
  Report runs added up, by DUE date (not by closing date).

  Error block: unchanged.
  Rollback   : re-run sql/v2/49_usp_Insights_Dimension_TimelinessFY_v3.sql
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER PROCEDURE dbo.usp_Insights_Dimension_TimelinessFY
    @UserID INT, @CustomerID INT,
    @WindowStart DATETIME, @WindowEnd DATETIME,
    @AsOf DATETIME = NULL
AS
BEGIN
    SET NOCOUNT ON;

    IF @AsOf IS NULL SET @AsOf = SYSDATETIME();

    /*-- 0. PRE-FLIGHT ------------------------------------------------------*/
    IF NOT EXISTS (SELECT 1 FROM dbo.tvfInsightsScopePairs(@UserID, @CustomerID))
        THROW 51172, N'SCOPE DENIED - user has no authorised (branch, category) pairs for this tenant. Refusing to compute.', 1;

    /*-- Window is REQUIRED. Caller always resolves a picker choice to dates. */
    IF @WindowStart IS NULL OR @WindowEnd IS NULL
        THROW 51177, N'TIMELINESS - @WindowStart and @WindowEnd are required (resolve the period-picker choice to a concrete date range before calling).', 1;
    IF @WindowEnd <= @WindowStart
        THROW 51177, N'TIMELINESS - @WindowEnd must be strictly after @WindowStart.', 1;

    EXEC dbo.usp_Insights_AssertStatusCoverage;

    /*-- 1. WINDOW + SAME-WINDOW-LAST-YEAR COMPARATOR ---------------------- */
    DECLARE @prevWindowStart DATETIME = DATEADD(YEAR, -1, @WindowStart);
    DECLARE @prevWindowEnd   DATETIME = DATEADD(YEAR, -1, @WindowEnd);
    DECLARE @currentFyLabel VARCHAR(40) = CONCAT(CONVERT(VARCHAR(10), @WindowStart, 23), ' to ', CONVERT(VARCHAR(10), DATEADD(SECOND, -1, @WindowEnd), 23));
    DECLARE @previousFyLabel VARCHAR(40) = CONCAT(CONVERT(VARCHAR(10), @prevWindowStart, 23), ' to ', CONVERT(VARCHAR(10), DATEADD(SECOND, -1, @prevWindowEnd), 23));

    /*-- 2. SCOPED CLOSURE EVENTS WITH A TIMELINESS CLASSIFICATION ---------
       Every completed transaction (not just the latest), bucketed by the
       SCHEDULE's FY. resolved_terminal carries no Timeliness and is excluded
       from the denominator by construction (spec Sec.6.4). --------------*/
    /*  [PERF - CORRECTED 2026-09-04] SCOPE FIRST, then reach for the big tables.

        The original joined ComplianceScheduleOn (29.4M) and ComplianceTransaction
        (45.7M) with the tenant filter three joins deep, so neither table could be
        seeked. Measured on a 7-branch tenant:
            deployed (INNER HASH JOIN)  183,502 ms
            hint removed                 14,472 ms
            scope-first (this)              157 ms
        Same 1,181 events every time.

        Do NOT reintroduce a join hint - it forces join ORDER for the whole
        statement, including inside the inlined TVF, which is what made the
        deployed version pathological.                                        */
    IF OBJECT_ID('tempdb..#scoped') IS NOT NULL DROP TABLE #scoped;
    SELECT s.ComplianceInstanceID
    INTO #scoped
    /* [v5 2026-12-16] all four statutory Compliance Types, like the RegTrack dashboard */
    FROM dbo.tvfInsightsScopedInstancesAllTypes(@UserID, @CustomerID) s;
    CREATE CLUSTERED INDEX IX_scoped ON #scoped (ComplianceInstanceID);

    IF OBJECT_ID('tempdb..#events') IS NOT NULL DROP TABLE #events;
    SELECT cso.ComplianceInstanceID, cso.ScheduleOn, tm.Timeliness,
           CASE
               WHEN cso.ScheduleOn >= @WindowStart     AND cso.ScheduleOn < @WindowEnd     THEN 'current_fy'
               WHEN cso.ScheduleOn >= @prevWindowStart AND cso.ScheduleOn < @prevWindowEnd THEN 'previous_fy'
               ELSE 'outside_window'
           END AS FyBucket
    INTO #events
    FROM #scoped sc
    JOIN ComplianceScheduleOn  cso ON cso.ComplianceInstanceID = sc.ComplianceInstanceID
    /*  [v3 2026-10-27] the due date's LATEST transaction only - one row per due date
        (explicit seek on IX_CT_CSO_Dated_ID, never the view). */
    CROSS APPLY (SELECT TOP 1 t.StatusId, t.StatusChangedOn FROM ComplianceTransaction t
                 WHERE t.ComplianceScheduleOnID = cso.ID
                 ORDER BY t.Dated DESC, t.ID DESC) lt
    JOIN dbo.vInsightsStatusCurrent d ON d.StatusId = lt.StatusId
    /*  [v4 2026-12-15] both "Approved" ids are timed by closing date, as RegTrack does */
    CROSS APPLY (SELECT CASE
                     WHEN lt.StatusId NOT IN (7, 9) THEN d.Timeliness
                     WHEN CAST(lt.StatusChangedOn AS DATE) <= CAST(cso.ScheduleOn AS DATE) THEN 'on_time'
                     WHEN CAST(lt.StatusChangedOn AS DATE) >  CAST(cso.ScheduleOn AS DATE) THEN 'delayed'
                 END AS Timeliness) tm
    WHERE d.ClosureClass = 'completed' AND tm.Timeliness IS NOT NULL
      AND cso.ScheduleOn >= @prevWindowStart AND cso.ScheduleOn < @WindowEnd
      AND cso.IsActive = 1 AND cso.IsUpcomingNotDeleted = 1;   -- [v2] switched-off due dates do not count

    /*-- 3. THE 2 REAL FY ROWS ----------------------------------------------*/
    IF OBJECT_ID('tempdb..#rows') IS NOT NULL DROP TABLE #rows;
    SELECT b.FyBucket, b.FYLabel,
           ISNULL(x.CompletedEvents, 0) AS CompletedEvents,
           ISNULL(x.OnTimeEvents, 0) AS OnTimeEvents
    INTO #rows
    FROM (VALUES ('current_fy', @currentFyLabel), ('previous_fy', @previousFyLabel)) AS b(FyBucket, FYLabel)
    OUTER APPLY (
        SELECT COUNT(*) AS CompletedEvents,
               SUM(CASE WHEN e.Timeliness = 'on_time' THEN 1 ELSE 0 END) AS OnTimeEvents
        FROM #events e WHERE e.FyBucket = b.FyBucket
    ) x;

    DECLARE @currentCompleted INT = (SELECT CompletedEvents FROM #rows WHERE FyBucket = 'current_fy');
    DECLARE @currentOnTime    INT = (SELECT OnTimeEvents    FROM #rows WHERE FyBucket = 'current_fy');
    DECLARE @previousCompleted INT = (SELECT CompletedEvents FROM #rows WHERE FyBucket = 'previous_fy');
    DECLARE @previousOnTime    INT = (SELECT OnTimeEvents    FROM #rows WHERE FyBucket = 'previous_fy');

    DECLARE @currentOnTimePct DECIMAL(5,1) = CASE WHEN @currentCompleted = 0 THEN NULL ELSE CAST(100.0 * @currentOnTime / @currentCompleted AS DECIMAL(5,1)) END;
    DECLARE @previousOnTimePct DECIMAL(5,1) = CASE WHEN @previousCompleted = 0 THEN NULL ELSE CAST(100.0 * @previousOnTime / @previousCompleted AS DECIMAL(5,1)) END;

    /*-- Comparatives suppressed when either side has nothing to compare ---*/
    DECLARE @yoyChangePP DECIMAL(5,1) = CASE WHEN @currentOnTimePct IS NULL OR @previousOnTimePct IS NULL THEN NULL
                                              ELSE @currentOnTimePct - @previousOnTimePct END;
    DECLARE @fyTrend VARCHAR(12) = CASE WHEN @yoyChangePP IS NULL THEN NULL
                                         WHEN @yoyChangePP > 1.0 THEN 'improving'
                                         WHEN @yoyChangePP < -1.0 THEN 'declining'
                                         ELSE 'flat' END;

    /*-- 4. CONTROL TOTALS --------------------------------------------------*/
    SELECT 'control_totals' AS ResultSet,
           @CustomerID AS CustomerID, @AsOf AS AsOfUtc,
           @currentFyLabel AS CurrentFyLabel, @previousFyLabel AS PreviousFyLabel,
           @currentCompleted AS ClosuresCurrentFY, @previousCompleted AS ClosuresPreviousFY,
           @currentOnTimePct AS OnTimePctCurrentFY, @previousOnTimePct AS OnTimePctPreviousFY,
           @yoyChangePP AS YoyChangePP, @fyTrend AS FyTrend;

    /*-- 5. THE 2 REAL ROWS -----------------------------------------------*/
    SELECT 'rows' AS ResultSet,
           FyBucket, FYLabel, CompletedEvents, OnTimeEvents,
           CASE WHEN CompletedEvents = 0 THEN NULL
                ELSE CAST(100.0 * OnTimeEvents / CompletedEvents AS DECIMAL(5,1)) END AS OnTimePct
    FROM #rows
    ORDER BY CASE FyBucket WHEN 'current_fy' THEN 1 ELSE 2 END;

    /*-- 6. DETECTOR EMISSION POLICY - single-fact dimension, Eligible = 1 --*/
    IF OBJECT_ID('tempdb..#detector') IS NOT NULL DROP TABLE #detector;
    CREATE TABLE #detector (
        Detector   VARCHAR(40) PRIMARY KEY,
        Eligible   INT,
        Flagged    INT,
        FlaggedPct DECIMAL(5,1),
        EmitMode   VARCHAR(12)
    );
    INSERT #detector (Detector, Eligible, Flagged)
    SELECT 'ontime_declining', 1, CASE WHEN @fyTrend = 'declining' THEN 1 ELSE 0 END;

    UPDATE #detector SET FlaggedPct = CASE WHEN Eligible = 0 THEN 0 ELSE 100.0 * Flagged / Eligible END;
    UPDATE #detector SET EmitMode = CASE WHEN Flagged = 0 THEN 'none' ELSE 'individual' END;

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

    /*-- 7. TYPED ASSERTIONS ----------------------------------------------*/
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

    IF @currentOnTimePct IS NOT NULL
    INSERT #assert
    SELECT 'A-CURRENT', 'ontime_pct', @currentFyLabel, @currentOnTimePct, NULL, NULL,
           @previousOnTimePct, @yoyChangePP,
           CASE WHEN @yoyChangePP > 0 THEN 'better' WHEN @yoyChangePP < 0 THEN 'worse' ELSE NULL END,
           CASE WHEN @previousOnTimePct IS NULL THEN N'no year-over-year comparator - the same span one year earlier has no completed events with a known Timeliness classification' ELSE NULL END;

    SELECT 'assertions' AS ResultSet, * FROM #assert;

    /*-- 8. FINDINGS --------------------------------------------------------*/
    IF OBJECT_ID('tempdb..#find') IS NOT NULL DROP TABLE #find;
    CREATE TABLE #find (
        FindingId VARCHAR(20), Severity VARCHAR(10),
        Headline NVARCHAR(300), AssertionIds VARCHAR(400),
        NarrativeGuard NVARCHAR(300) NULL
    );

    INSERT #find
    SELECT 'F-DECLINE', 'medium',
           CONCAT(N'On-time closure rate fell ', ABS(@yoyChangePP), N'pp year-over-year, from ',
                  @previousOnTimePct, N'% (', @previousFyLabel, N') to ', @currentOnTimePct, N'% (', @currentFyLabel, N')'),
           'A-CURRENT', NULL
    WHERE (SELECT EmitMode FROM #detector WHERE Detector = 'ontime_declining') = 'individual';

    SELECT 'findings' AS ResultSet, * FROM #find;

    /*-- 9. DATA-QUALITY NOTES ----------------------------------------------*/
    /*  [ADDED 2026-09-10, handoff] AppliesToMetric binds each declaration to the value it
        constrains, so the narrative layer can look it up instead of inferring it. Some caveats
        exist ONLY here - attached to no assertion and no finding. */
    SELECT 'data_quality' AS ResultSet, Issue,
           CASE Issue
                   WHEN 'window'                               THEN 'OnTimePctCurrentFY'
                   WHEN 'compliance_types'                     THEN 'OnTimePctCurrentFY'
                   WHEN 'no_completed_events_in_window'        THEN 'OnTimePctCurrentFY'
                   WHEN 'no_year_over_year_comparator'         THEN 'YoyChangePP'
                   ELSE NULL END AS AppliesToMetric,
           Detail
    FROM (
        SELECT 'compliance_types' AS Issue,
               N'Counts Statutory, Statutory Checklist, Event Based and Event Based Checklist compliances together, like the RegTrack dashboard. Internal is not included.' AS Detail
        UNION ALL
        SELECT 'window' AS Issue,
               CONCAT(N'On-time rate for completed work whose DUE DATE falls in ',
                      CONVERT(VARCHAR(10), @WindowStart, 23), N' to ', CONVERT(VARCHAR(10), DATEADD(SECOND, -1, @WindowEnd), 23),
                      N'. Year-over-year is the same span one year earlier (',
                      CONVERT(VARCHAR(10), @prevWindowStart, 23), N' to ', CONVERT(VARCHAR(10), DATEADD(SECOND, -1, @prevWindowEnd), 23), N').') AS Detail
        UNION ALL
        SELECT 'no_completed_events_in_window',
               N'No completed closure events with a known Timeliness classification in the supplied window - OnTimePctCurrentFY cannot be assessed and is not reported as 0%.'
        WHERE @currentCompleted = 0
        UNION ALL
        SELECT 'no_year_over_year_comparator',
               N'The same span one year earlier has no completed closure events with a known Timeliness classification - year-over-year comparison suppressed.'
        WHERE @previousCompleted = 0
    ) q;

    DROP TABLE #scoped; DROP TABLE #events; DROP TABLE #rows; DROP TABLE #detector; DROP TABLE #assert; DROP TABLE #find;
END
GO
IF CHARINDEX('[v5 2026-12-16]', OBJECT_DEFINITION(OBJECT_ID('dbo.usp_Insights_Dimension_TimelinessFY'))) > 0
    PRINT 'OK - usp_Insights_Dimension_TimelinessFY is installed in ' + DB_NAME() + '.';
ELSE
    RAISERROR('NOT INSTALLED - usp_Insights_Dimension_TimelinessFY. Check the database (vitComplianceSystem) and that this login may alter it.', 16, 1);
GO
