/* Prod patch 2026-11-23 - Detailed Report parity on top of PROD's own current code.
   Changes (marked [FIX n 2026-11-23]): Fix 1 (due date needs a latest transaction), Fix 3 (deactivated performer still counts); Fix 2 not needed - Act does not use risk.
   Everything else is prod's existing code, unchanged. Rollback: rollback/12_usp_Insights_Dimension_Act.sql */
/* =====================================================================
   dbo.usp_Insights_Dimension_Act

   [OPTIMIZED 2026-10-06] Replaced dbo.tvfInsightsScopedInstances with staged
   temp tables (#cbbranch, #entassign, #tempuser_a, #assignedInst).
   The TVF's plan reached Act through the category column instead of the key,
   scanning Act once per assignment row (~13k full scans, ~130M logical reads).
   Measured on UserID 56762 / CustomerID 1926, window 2026-07-07 .. 2026-10-04:
     before ~63 s (up to ~121 s), after ~0.3 s.
   control_totals verified identical to the previous version for those parameters.

   Scope rules preserved:
     - #cbbranch      : tenant's active branches (CustomerID, IsDeleted = 0, Status = 1)
     - #entassign     : user's DISTINCT (branch, category) pairs, restricted to this
                        tenant's active branches and an active customer
                        (same as tvfInsightsScopePairs)
     - #tempuser_a    : tenant's active users
     - #assignedInst  : DISTINCT instances with an active performer (RoleID = 3);
                        DISTINCT guarantees one row per instance (EXISTS semantics)

   KEEP IN SYNC with tvfInsightsScopedInstances / tvfInsightsScopePairs if their
   filters change.
   ===================================================================== */
/*===========================================================================
  RegTrack Insights - v8 (2026-12-18): Act counts imprisonment per due date, as the Detailed
  Report (Kendo_DetailedReport_Details_Pagination_2) does, and names the largest regulator
  Object : dbo.usp_Insights_Dimension_Act
  Base   : the copy live on prod on 2026-12-18 (prod patch 2026-11-23 + the 2026-10-06 speed-up
           described above, both kept)

  Change : [v8] marks every change.
    - ImprisonmentInstances, ImprisonmentOverdue: due dates of the act, not compliances.
      Instances, Overdue and BranchesCovered already matched the report and are unchanged.
    - Largest regulator: only a real regulator from the Regulator master - not the "NA" /
      "Not Applicable" placeholder or an act with no regulator (testers saw "regulator ID 60",
      which is that placeholder). The A-REG assertion now carries the regulator's name.
    - LargestRegulatorInstances added to control_totals (due dates under that regulator). The
      app and prompt composition_freehand_act_v3 already read it; this copy never returned it.
    - New note regulator_not_recorded: how many due dates sit under acts with no real regulator.
  Errors : unchanged.
  Rollback: rollback/usp_Insights_Dimension_Act_prod_2026-11-23.sql
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER PROCEDURE dbo.usp_Insights_Dimension_Act
    @UserID      INT,
    @CustomerID  INT,
    @WindowStart DATETIME,
    @WindowEnd   DATETIME,
    @AsOf        DATETIME = NULL
AS
BEGIN
    SET NOCOUNT ON;
    IF @AsOf IS NULL SET @AsOf = GETDATE();

    -- Active branches of this tenant
    IF OBJECT_ID('tempdb..#cbbranch') IS NOT NULL DROP TABLE #cbbranch;
    SELECT ID
    INTO #cbbranch
    FROM CustomerBranch
    WHERE CustomerID = @CustomerID AND IsDeleted = 0 AND Status = 1;

    -- User's (branch, category) pairs, restricted to this tenant's active branches
    IF OBJECT_ID('tempdb..#entassign') IS NOT NULL DROP TABLE #entassign;
    SELECT DISTINCT ea.BranchID, ea.ComplianceCatagoryID   -- NOTE: schema misspelling
    INTO #entassign
    FROM EntitiesAssignment ea
    JOIN #cbbranch cb ON cb.ID = ea.BranchID
    JOIN Customer  cu ON cu.ID = @CustomerID AND cu.IsDeleted = 0   -- active tenant
    WHERE ea.UserID = @UserID;

    IF NOT EXISTS (SELECT 1 FROM #entassign)
        THROW 51090, N'SCOPE DENIED - user has no authorised (branch, category) pairs for this tenant. Refusing to compute.', 1;

    EXEC dbo.usp_Insights_AssertStatusCoverage;

    -- Active users of this tenant
    IF OBJECT_ID('tempdb..#tempuser_a') IS NOT NULL DROP TABLE #tempuser_a;
    SELECT ID
    INTO #tempuser_a
    FROM [User]
    WHERE CustomerID = @CustomerID AND IsDeleted = 0;   -- [FIX 3 2026-11-23] a deactivated performer still counts (Detailed Report has IsActive commented out)

    -- Instances with at least one active performer (RoleID 3) - unique, so a JOIN can't duplicate
    IF OBJECT_ID('tempdb..#assignedInst') IS NOT NULL DROP TABLE #assignedInst;
    SELECT DISTINCT CA.ComplianceInstanceID
    INTO #assignedInst
    FROM ComplianceAssignment CA
    JOIN #tempuser_a U ON U.ID = CA.UserID
    WHERE CA.RoleID = 3;
    CREATE UNIQUE CLUSTERED INDEX IX_ai ON #assignedInst (ComplianceInstanceID);

    -- Scoped instances (replaces dbo.tvfInsightsScopedInstances)
    IF OBJECT_ID('tempdb..#inst') IS NOT NULL DROP TABLE #inst;
    SELECT
        i.ID                   AS ComplianceInstanceID,
        i.CustomerBranchID     AS BranchID,
        a.ComplianceCategoryId AS CategoryId,
        i.ComplianceID,
        c.RiskType,
        c.Imprisonment,
        c.NatureOfCompliance,
        c.ComplianceType,
        a.ID                   AS ActID
    INTO #inst
    FROM ComplianceInstance i
    JOIN #assignedInst     ai ON ai.ComplianceInstanceID = i.ID
    JOIN #cbbranch         cb ON cb.ID = i.CustomerBranchID
    JOIN Compliance_Master c  ON c.ID  = i.ComplianceID
    JOIN Act               a  ON a.ID  = c.ActID
    JOIN #entassign        EA ON EA.BranchID = cb.ID
                             AND EA.ComplianceCatagoryID = a.ComplianceCategoryId
    WHERE i.IsDeleted = 0
      AND c.IsDeleted = 0
      AND a.IsDeleted = 0
      AND (c.ComplinceVisible = 1 OR c.ComplinceVisible IS NULL);   -- [TRAP] column misspelled in the schema

    CREATE CLUSTERED INDEX IX_inst ON #inst (ActID, ComplianceInstanceID);

    IF @WindowStart IS NULL OR @WindowEnd IS NULL
        THROW 51093, N'ACT DIMENSION - @WindowStart and @WindowEnd are required (resolve the period-picker choice to a concrete date range before calling).', 1;
    IF @WindowEnd <= @WindowStart
        THROW 51093, N'ACT DIMENSION - @WindowEnd must be strictly after @WindowStart.', 1;

    IF OBJECT_ID('tempdb..#occ') IS NOT NULL DROP TABLE #occ;
    SELECT
        cso.ID AS ScheduleOnID,
        cso.ComplianceInstanceID,
        i.ActID,
        cso.ScheduleOn
    INTO #occ
    FROM #inst i
    JOIN ComplianceScheduleOn cso ON cso.ComplianceInstanceID = i.ComplianceInstanceID
    WHERE cso.ScheduleOn >= @WindowStart AND cso.ScheduleOn < @WindowEnd
      AND cso.IsActive = 1 AND cso.IsUpcomingNotDeleted = 1
      AND EXISTS (SELECT 1                                   -- [FIX 1 2026-11-23] Detailed Report #PartB: the latest-dated transaction
                  FROM ComplianceTransaction t               --   of this due date must exist and carry a status
                  JOIN ComplianceStatus st ON st.ID = t.StatusId   -- that exists in ComplianceStatus
                  WHERE t.ComplianceScheduleOnID = cso.ID
                    AND t.Dated = (SELECT MAX(t2.Dated) FROM ComplianceTransaction t2
                                   WHERE t2.ComplianceScheduleOnID = cso.ID));
    CREATE CLUSTERED INDEX IX_occ ON #occ (ActID, ScheduleOnID);
    CREATE NONCLUSTERED INDEX IX_occ_inst ON #occ (ComplianceInstanceID);

    DELETE i FROM #inst i
    WHERE NOT EXISTS (SELECT 1 FROM #occ o WHERE o.ComplianceInstanceID = i.ComplianceInstanceID);

    -- [OPTIMIZED 2026-10-05] #occ already guarantees full scope (branch+category) and
    -- active-performer membership, inherited from #inst. Join #occ directly to
    -- tvfInsightsLatestStatus (status/transaction lookup only, no re-scoping).
    -- The window filter is not repeated: #occ was already built with it.
    IF OBJECT_ID('tempdb..#ovdocc') IS NOT NULL DROP TABLE #ovdocc;
    SELECT DISTINCT ls.ComplianceScheduleOnID   -- [v8] prod tvfInsightsLatestStatus repeats a due date once per performer
    INTO #ovdocc
    FROM #occ x
    JOIN dbo.tvfInsightsLatestStatus(@CustomerID, @AsOf) ls ON ls.ComplianceScheduleOnID = x.ScheduleOnID
    JOIN dbo.vInsightsStatusCurrent d ON d.StatusId = ls.StatusId
    WHERE d.OverdueEligible = 1
      AND ls.ScheduleOn < CAST(@AsOf AS DATE);
    CREATE CLUSTERED INDEX IX_ovdocc ON #ovdocc (ComplianceScheduleOnID);

    -- [OPTIMIZED 2026-10-05] Built ONCE here - distinct overdue ComplianceInstanceIDs,
    -- reused by the imprisonment-overdue calc below instead of re-joining #occ/#ovdocc.
    IF OBJECT_ID('tempdb..#overdueInstances') IS NOT NULL DROP TABLE #overdueInstances;
    SELECT DISTINCT x.ComplianceInstanceID
    INTO #overdueInstances
    FROM #occ x
    JOIN #ovdocc v ON v.ComplianceScheduleOnID = x.ScheduleOnID;
    CREATE CLUSTERED INDEX IX_overdueInstances ON #overdueInstances (ComplianceInstanceID);

    IF OBJECT_ID('tempdb..#act') IS NOT NULL DROP TABLE #act;
    SELECT DISTINCT a.ID AS ActID, a.Name AS ActName, a.State, a.StateID,
           a.RegulatorID, a.ComplianceCategoryId AS CategoryId, a.StartDate
    INTO #act
    FROM Act a
    WHERE EXISTS (SELECT 1 FROM #inst i WHERE i.ActID = a.ID);

    -- [OPTIMIZED 2026-10-05] Built ONCE here - was a correlated subquery re-scanning
    -- #inst once per Act row (COUNT(DISTINCT BranchID) WHERE ActID = a.ActID below).
    IF OBJECT_ID('tempdb..#branchesByAct') IS NOT NULL DROP TABLE #branchesByAct;
    SELECT i.ActID, COUNT(DISTINCT i.BranchID) AS BranchesCovered
    INTO #branchesByAct
    FROM #inst i
    GROUP BY i.ActID;
    CREATE CLUSTERED INDEX IX_branchesByAct ON #branchesByAct (ActID);

    IF OBJECT_ID('tempdb..#rows') IS NOT NULL DROP TABLE #rows;
    CREATE TABLE #rows (
        ActID                 INT            NOT NULL PRIMARY KEY,
        ActName               NVARCHAR(2000) NULL,
        State                 NVARCHAR(200)  NULL,
        RegulatorID           INT            NULL,
        CategoryId            INT            NULL,
        Instances             INT            NOT NULL,
        Overdue               INT            NOT NULL,
        OverduePct            DECIMAL(5,1)   NULL,
        ImprisonmentInstances INT            NOT NULL,
        ImprisonmentOverdue   INT            NOT NULL,
        BranchesCovered       INT            NOT NULL,
        StartDate             DATETIME       NULL,
        OverdueRank           INT            NULL,
        Flags                 VARCHAR(200)   NULL
    );

    INSERT #rows (ActID, ActName, State, RegulatorID, CategoryId, Instances, Overdue,
                  ImprisonmentInstances, ImprisonmentOverdue, BranchesCovered, StartDate)
    SELECT
        a.ActID, a.ActName, a.State, a.RegulatorID, a.CategoryId,
        COUNT(x.ScheduleOnID),
        SUM(CASE WHEN v.ComplianceScheduleOnID IS NOT NULL THEN 1 ELSE 0 END),
        ISNULL(MAX(ii.ImprisonmentInstances), 0),
        ISNULL(MAX(ii.ImprisonmentOverdue), 0),
        ISNULL(MAX(b.BranchesCovered), 0),
        a.StartDate
    FROM #act a
    LEFT JOIN #occ           x ON x.ActID = a.ActID
    LEFT JOIN #ovdocc        v ON v.ComplianceScheduleOnID = x.ScheduleOnID
    LEFT JOIN #branchesByAct b ON b.ActID = a.ActID
    LEFT JOIN (
        -- [v8] Per due date (#occ), not per compliance (#inst).
        SELECT x3.ActID,
               SUM(CASE WHEN i3.Imprisonment = 1 THEN 1 ELSE 0 END) AS ImprisonmentInstances,
               SUM(CASE WHEN i3.Imprisonment = 1 AND v3.ComplianceScheduleOnID IS NOT NULL THEN 1 ELSE 0 END) AS ImprisonmentOverdue
        FROM #occ x3
        JOIN #inst i3        ON i3.ComplianceInstanceID = x3.ComplianceInstanceID
        LEFT JOIN #ovdocc v3 ON v3.ComplianceScheduleOnID = x3.ScheduleOnID
        GROUP BY x3.ActID
    ) ii ON ii.ActID = a.ActID
    GROUP BY a.ActID, a.ActName, a.State, a.RegulatorID, a.CategoryId, a.StartDate;

    DECLARE @rowSum      INT = (SELECT ISNULL(SUM(Instances),0) FROM #rows);
    DECLARE @scopedTotal INT = (SELECT COUNT(*) FROM #occ);
    -- [FIX 2026-10-01] ScopedInstances = distinct instances, not occurrences. @scopedTotal
    -- (from #occ) stays the occurrence-level denominator (RegTrack parity, unchanged).
    DECLARE @scopedInstancesDistinct INT = (SELECT COUNT(*) FROM #inst);
    DECLARE @unlinked    INT = (SELECT COUNT(*) FROM #occ o JOIN #inst i ON i.ComplianceInstanceID = o.ComplianceInstanceID WHERE i.ActID IS NULL);
    DECLARE @orphan      INT = (SELECT COUNT(*) FROM #inst i
                                WHERE i.ActID IS NOT NULL
                                  AND NOT EXISTS (SELECT 1 FROM #act a WHERE a.ActID = i.ActID));

    IF @orphan > 0
        THROW 51091, N'ACT DIMENSION RECONCILIATION FAILED - an instance carries an ActID absent from the Act master. This is a referential break, not a linkage gap. Refusing to publish.', 1;

    IF @rowSum + @unlinked <> @scopedTotal
        THROW 51092, N'ACT DIMENSION RECONCILIATION FAILED - per-Act sums plus the unlinked bucket do not tie to the scoped occurrence total. Refusing to publish.', 1;

    DECLARE @hasAnyObligations BIT = CASE WHEN @scopedTotal > 0 THEN 1 ELSE 0 END;
    DECLARE @tenantOverduePct DECIMAL(5,1) =
        CASE WHEN @scopedTotal = 0 THEN 0 ELSE 100.0 * (SELECT COUNT(*) FROM #ovdocc) / @scopedTotal END;

    UPDATE #rows SET
        OverduePct = CASE WHEN Instances = 0 THEN 0 ELSE 100.0 * Overdue / Instances END;

    DECLARE @materialityFloor INT = 50;
    DECLARE @materialMembers  INT = (SELECT COUNT(*) FROM #rows WHERE Instances >= @materialityFloor);
    DECLARE @rankDegraded     BIT = CASE WHEN @materialMembers < 2 THEN 1 ELSE 0 END;
    DECLARE @rankFloor        INT = CASE WHEN @rankDegraded = 1 THEN 1 ELSE @materialityFloor END;

    ;WITH r AS (SELECT ActID, RANK() OVER (ORDER BY OverduePct DESC) AS rk
                FROM #rows WHERE Instances >= @rankFloor)
    UPDATE #rows SET OverdueRank = r.rk FROM #rows JOIN r ON r.ActID = #rows.ActID;

    IF OBJECT_ID('tempdb..#spread') IS NOT NULL DROP TABLE #spread;
    SELECT r.ActName,
           COUNT(*)                AS StatesCovered,
           SUM(r.Instances)        AS Instances,
           MIN(r.OverduePct)       AS MinOverduePct,
           MAX(r.OverduePct)       AS MaxOverduePct,
           MAX(r.OverduePct) - MIN(r.OverduePct) AS SpreadPP
    INTO #spread
    FROM #rows r
    WHERE r.Instances >= @rankFloor AND r.State IS NOT NULL
    GROUP BY r.ActName
    HAVING COUNT(*) >= 2;

    DECLARE @medianStart DATETIME =
        (SELECT TOP 1 PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY CAST(StartDate AS FLOAT)) OVER ()
         FROM #rows WHERE StartDate IS NOT NULL);

    UPDATE #rows SET Flags =
        STUFF(
            CASE WHEN @hasAnyObligations = 1 AND Instances >= @rankFloor
                  AND EXISTS (SELECT 1 FROM #spread s WHERE s.ActName = #rows.ActName AND s.SpreadPP >= 20.0)
                 THEN ',act_state_divergence' ELSE '' END +
            CASE WHEN @hasAnyObligations = 1 AND Instances >= @rankFloor
                  AND @medianStart IS NOT NULL AND StartDate > @medianStart
                  AND OverduePct > @tenantOverduePct
                 THEN ',emerging_law_adoption_lag' ELSE '' END
        , 1, 1, '');

    -- [v8] Only a real regulator: present in the Regulator master, not deleted, and not the
    -- "NA" / "Not Applicable" placeholder that acts with no regulator point at.
    IF OBJECT_ID('tempdb..#realReg') IS NOT NULL DROP TABLE #realReg;
    SELECT rg.ID AS RegulatorID, rg.Name AS RegulatorName
    INTO #realReg
    FROM Regulator rg
    WHERE ISNULL(rg.IsDeleted, 0) = 0
      AND LTRIM(RTRIM(ISNULL(rg.Name, N''))) NOT IN (N'', N'NA', N'N/A', N'Not Applicable')
      AND LTRIM(RTRIM(ISNULL(rg.ShortName, N''))) <> N'Not Applicable'
      AND rg.ID IN (SELECT RegulatorID FROM #rows WHERE RegulatorID IS NOT NULL);

    DECLARE @topRegulatorShare DECIMAL(5,1) = NULL;
    DECLARE @topRegulatorId INT = NULL;
    DECLARE @topRegulatorInstances INT = NULL;
    DECLARE @topRegulatorName NVARCHAR(500) = NULL;
    DECLARE @noRegulatorDueDates INT = (
        SELECT ISNULL(SUM(r0.Instances), 0) FROM #rows r0
        WHERE NOT EXISTS (SELECT 1 FROM #realReg g0 WHERE g0.RegulatorID = r0.RegulatorID));
    IF @hasAnyObligations = 1
        SELECT TOP 1 @topRegulatorId        = r.RegulatorID,
                     @topRegulatorName      = MAX(g.RegulatorName),
                     @topRegulatorInstances = SUM(r.Instances),
                     @topRegulatorShare     = CAST(100.0 * SUM(r.Instances) / @scopedTotal AS DECIMAL(5,1))
        FROM #rows r
        JOIN #realReg g ON g.RegulatorID = r.RegulatorID
        GROUP BY r.RegulatorID
        HAVING SUM(r.Instances) > 0
        ORDER BY SUM(r.Instances) DESC, r.RegulatorID;

    SELECT
        'control_totals'             AS ResultSet,
        @scopedInstancesDistinct     AS ScopedInstances,
        @rowSum                      AS SumOfRows,
        CAST(1 AS BIT)               AS Reconciled,
        (SELECT COUNT(*) FROM #ovdocc) AS OverdueInstances,
        @tenantOverduePct            AS TenantOverduePct,
        (SELECT COUNT(*) FROM #rows) AS ActsReported,
        (SELECT COUNT(DISTINCT ActName) FROM #rows) AS DistinctActNames,
        (SELECT COUNT(DISTINCT State) FROM #rows WHERE State IS NOT NULL) AS StatesCovered,
        (SELECT COUNT(*) FROM #spread) AS ActsSpanningMultipleStates,
        @unlinked                    AS UnlinkedInstances,
        CAST(CASE WHEN @scopedTotal = 0 THEN 0
                  ELSE 100.0 * @unlinked / @scopedTotal END AS DECIMAL(5,1)) AS UnlinkedPct,
        @topRegulatorId              AS LargestRegulatorId,
        @topRegulatorInstances       AS LargestRegulatorInstances,   -- [v8]
        @topRegulatorShare           AS LargestRegulatorSharePct;

    SELECT 'rows' AS ResultSet, * FROM #rows ORDER BY Instances DESC;

    IF OBJECT_ID('tempdb..#detector') IS NOT NULL DROP TABLE #detector;
    CREATE TABLE #detector (
        Detector VARCHAR(40) PRIMARY KEY, Eligible INT, Flagged INT,
        FlaggedPct DECIMAL(5,1), EmitMode VARCHAR(12));

    -- [OPTIMIZED 2026-10-05] @material and @rankable are the exact same query - computed once, reused.
    DECLARE @material INT = (SELECT COUNT(*) FROM #rows WHERE Instances >= @rankFloor);
    DECLARE @rankable INT = @material;

    INSERT #detector (Detector, Eligible, Flagged)
    SELECT 'act_state_divergence', @material,
           (SELECT COUNT(*) FROM #rows WHERE Flags LIKE '%act_state_divergence%')
    UNION ALL SELECT 'emerging_law_adoption_lag', @material,
           (SELECT COUNT(*) FROM #rows WHERE Flags LIKE '%emerging_law_adoption_lag%');

    UPDATE #detector SET FlaggedPct = CASE WHEN Eligible = 0 THEN 0 ELSE 100.0 * Flagged / Eligible END;
    UPDATE #detector
       SET EmitMode = CASE WHEN Flagged = 0        THEN 'none'
                           WHEN Eligible <= 5      THEN 'individual'
                           WHEN FlaggedPct > 20.0  THEN 'aggregate'
                           ELSE 'individual' END;

    IF EXISTS (SELECT 1 FROM #detector WHERE Flagged > Eligible)
        THROW 51040, N'DETECTOR CONTRACT VIOLATED - a detector flagged more rows than it declared eligible. Flagged and Eligible must come from the same population. Refusing to emit.', 1;

    SELECT 'detector_policy' AS ResultSet, * FROM #detector;

    IF OBJECT_ID('tempdb..#assert') IS NOT NULL DROP TABLE #assert;
    CREATE TABLE #assert (
        AssertionId VARCHAR(20), Metric VARCHAR(60), ScopeLabel NVARCHAR(2050),
        Value DECIMAL(18,2), Rank_ INT NULL, OfN INT NULL,
        ComparatorValue DECIMAL(18,2) NULL, VsComparatorPP DECIMAL(9,2) NULL,
        Direction VARCHAR(10) NULL, Caveat NVARCHAR(500) NULL);

    INSERT #assert VALUES ('A-TENANT','overdue_pct',N'tenant',@tenantOverduePct,NULL,NULL,NULL,NULL,NULL,NULL);

    DECLARE @tiedAtTop INT = (SELECT COUNT(*) FROM #rows WHERE Instances >= @rankFloor AND OverdueRank = 1);

    IF @rankable >= 2
    INSERT #assert
    SELECT TOP 1 'A-WORST-ACT','overdue_pct',
           CONCAT(ActName, CASE WHEN State IS NULL THEN N'' ELSE CONCAT(N' (', State, N')') END),
           OverduePct,OverdueRank,@rankable,
           @tenantOverduePct, OverduePct - @tenantOverduePct,
           CASE WHEN OverduePct > @tenantOverduePct THEN 'worse' ELSE 'better' END,
           NULLIF(CONCAT(
               CASE WHEN @rankDegraded = 1
                    THEN CONCAT(N'degraded_ranking_sample: no Act reaches the ', @materialityFloor,
                                N'-instance materiality floor. ') ELSE N'' END,
               CASE WHEN @tiedAtTop > 1
                    THEN CONCAT(N'tied_at_top: ', @tiedAtTop, N' Acts share this rate - not uniquely the highest. ')
                    ELSE N'' END), N'')
    FROM #rows WHERE Instances >= @rankFloor ORDER BY OverduePct DESC, Instances DESC;

    IF EXISTS (SELECT 1 FROM #rows WHERE ImprisonmentOverdue > 0)
    INSERT #assert
    SELECT TOP 1 'A-WORST-ACT-EXP','imprisonment_overdue_count', ActName, ImprisonmentOverdue, NULL,
           (SELECT SUM(ImprisonmentOverdue) FROM #rows), NULL, NULL, 'worse',
           N'ranked by CONSEQUENCE - overdue obligations carrying personal liability - not by rate.'
    FROM #rows WHERE ImprisonmentOverdue > 0 ORDER BY ImprisonmentOverdue DESC, Overdue DESC;

    IF (SELECT EmitMode FROM #detector WHERE Detector='act_state_divergence') = 'individual'
        INSERT #assert
        SELECT TOP 5 'A-DIV-' + CAST(ROW_NUMBER() OVER (ORDER BY s.Instances DESC) AS VARCHAR(5)),
               'overdue_spread_pp', s.ActName, s.SpreadPP, NULL, s.StatesCovered,
               s.MinOverduePct, s.MaxOverduePct - s.MinOverduePct, 'worse',
               N'act_state_divergence: the same law, executed differently by state - the law is not the variable'
        FROM #spread s WHERE s.SpreadPP >= 20.0 ORDER BY s.Instances DESC;
    ELSE IF (SELECT EmitMode FROM #detector WHERE Detector='act_state_divergence') = 'aggregate'
        INSERT #assert
        SELECT 'A-DIV-AGG','acts_diverging_by_state',N'tenant',
               Flagged, NULL, Eligible, NULL, FlaggedPct, 'worse',
               N'aggregate - execution varies by state across many laws, not a handful of exceptions'
        FROM #detector WHERE Detector='act_state_divergence';

    IF (SELECT EmitMode FROM #detector WHERE Detector='emerging_law_adoption_lag') = 'individual'
        INSERT #assert
        SELECT TOP 5 'A-LAG-' + CAST(ROW_NUMBER() OVER (ORDER BY Instances DESC) AS VARCHAR(5)),
               'overdue_pct', ActName, OverduePct, NULL, NULL,
               @tenantOverduePct, OverduePct - @tenantOverduePct, 'worse',
               N'emerging_law_adoption_lag: recency inferred from Act.StartDate, NOT from a confirmed emerging-law list - state as a hypothesis'
        FROM #rows WHERE Flags LIKE '%emerging_law_adoption_lag%' ORDER BY Instances DESC;
    ELSE IF (SELECT EmitMode FROM #detector WHERE Detector='emerging_law_adoption_lag') = 'aggregate'
        INSERT #assert
        SELECT 'A-LAG-AGG','recent_laws_with_adoption_lag',N'tenant',
               Flagged, NULL, Eligible, NULL, FlaggedPct, 'worse',
               N'aggregate - recency inferred from Act.StartDate, not a confirmed emerging-law list'
        FROM #detector WHERE Detector='emerging_law_adoption_lag';

    IF @topRegulatorShare IS NOT NULL
    INSERT #assert
    VALUES ('A-REG','regulator_share_pct',
            LEFT(@topRegulatorName, 2000), @topRegulatorShare, NULL, @topRegulatorInstances, NULL, NULL, NULL,
            N'share of due dates in the period under acts of this regulator');   -- [v8] name, not ID

    SELECT 'assertions' AS ResultSet, * FROM #assert;

    IF OBJECT_ID('tempdb..#find') IS NOT NULL DROP TABLE #find;
    CREATE TABLE #find (FindingId VARCHAR(20), Severity VARCHAR(10),
        Headline NVARCHAR(1000), AssertionIds VARCHAR(400), NarrativeGuard NVARCHAR(500) NULL);

    INSERT #find
    SELECT 'F-WORST-ACT','high',
           CONCAT(N'', ScopeLabel, N' has the highest overdue rate at ', Value, N'%'),
           'A-WORST-ACT,A-TENANT', NULL
    FROM #assert WHERE AssertionId = 'A-WORST-ACT' AND Direction = 'worse';

    INSERT #find
    SELECT 'F-DIV','high',
           CONCAT(N'', ScopeLabel, N' varies by ', Value, N' points across ', OfN, N' states'),
           AssertionId,
           N'The law is identical in each state - the variation is execution, not regulation. Do not attribute it to the law being harder somewhere.'
    FROM #assert WHERE AssertionId LIKE 'A-DIV-[0-9]%';

    INSERT #find
    SELECT 'F-DIV-AGG','medium',
           CONCAT(N'', CAST(Value AS INT), N' of ', OfN, N' Acts (', VsComparatorPP,
                  N'%) are executed materially differently across states'),
           AssertionId, NULL
    FROM #assert WHERE AssertionId = 'A-DIV-AGG';

    INSERT #find
    SELECT 'F-LAG','medium',
           CONCAT(N'', ScopeLabel, N' runs at ', Value, N'% overdue, above the tenant average'),
           AssertionId,
           N'Recency is inferred from Act.StartDate, not a confirmed emerging-law list. Present as a hypothesis to verify, never as an established adoption problem.'
    FROM #assert WHERE AssertionId LIKE 'A-LAG-[0-9]%';

    INSERT #find
    SELECT 'F-LAG-AGG','info',
           CONCAT(N'', CAST(Value AS INT), N' of ', OfN, N' recently-started Acts (', VsComparatorPP,
                  N'%) run above the tenant overdue rate'),
           AssertionId,
           N'Recency inferred from Act.StartDate. Present as a hypothesis, not a conclusion.'
    FROM #assert WHERE AssertionId = 'A-LAG-AGG';

    SELECT 'findings' AS ResultSet, * FROM #find;

    SELECT 'data_quality' AS ResultSet, Issue,
           CASE Issue
                   WHEN 'window'                          THEN 'ScopedInstances'
                   WHEN 'flow_metric_drift'               THEN 'OverduePct'
                   WHEN 'emerging_law_proxy'              THEN 'ActsReported'
                   WHEN 'acts_without_state'              THEN 'StatesCovered'
                   WHEN 'instances_not_linked_to_an_act'  THEN 'UnlinkedPct'
                   WHEN 'occurrence_level_counting'       THEN 'Instances'
                   WHEN 'regulator_not_recorded'          THEN 'LargestRegulatorSharePct'
                   ELSE NULL END AS AppliesToMetric,
           Detail FROM (
        SELECT 'window' AS Issue,
               CONCAT(N'Scoped to obligations with a scheduled occurrence between ',
                      CONVERT(VARCHAR(10), @WindowStart, 23), N' and ', CONVERT(VARCHAR(10), @WindowEnd, 23),
                      N'. An obligation with no occurrence in this window is excluded entirely, not just its '
                    + N'overdue figures - it will not appear in any row here even if it exists cumulatively.') AS Detail
        UNION ALL
        SELECT 'occurrence_level_counting' AS Issue,
               N'[v8 2026-12-18] Every figure per act counts due dates in the period, as rows of '
             + N'RegTrack''s Detailed Report: Instances, Overdue, ImprisonmentInstances, ImprisonmentOverdue.' AS Detail
        UNION ALL
        SELECT 'regulator_not_recorded' AS Issue,
               CONCAT(N'', @noRegulatorDueDates, N' due date(s) in this period are under acts with no regulator '
                    + N'recorded (no regulator, or the "Not Applicable" placeholder). They are left out of the '
                    + N'largest-regulator figure.') AS Detail
        WHERE @noRegulatorDueDates > 0
        UNION ALL
        SELECT 'flow_metric_drift' AS Issue,
               N'Overdue is a live figure and moves between runs; stock metrics are stable.' AS Detail
        UNION ALL
        SELECT 'emerging_law_proxy',
               N'"Emerging law" is not a field in the schema. Adoption-lag detection uses Act.StartDate '
             + N'relative to this tenant''s own Act population as a proxy. Any adoption-lag statement is a '
             + N'hypothesis to confirm with the BA, not an established finding. (Open item.)'
        WHERE EXISTS (SELECT 1 FROM #rows WHERE Flags LIKE '%emerging_law_adoption_lag%')
        UNION ALL
        SELECT 'acts_without_state',
               CONCAT(N'', COUNT(*), N' Act(s) in this scope carry no State value, so they are excluded '
                    + N'from the Act-by-state comparison.')
        FROM #rows WHERE State IS NULL HAVING COUNT(*) > 0
        UNION ALL
        SELECT 'instances_not_linked_to_an_act',
               CONCAT(N'', @unlinked, N' obligation(s) in this scope are not linked to any Act. They are '
                    + N'counted in the tenant total but appear in NO Act row, so every per-Act figure '
                    + N'below excludes them and the rows do not sum to the scoped total. A configuration '
                    + N'gap, not a defect.')
        WHERE @unlinked > 0
    ) q;

    DROP TABLE #inst; DROP TABLE #occ; DROP TABLE #ovdocc; DROP TABLE #overdueInstances;
    DROP TABLE #act; DROP TABLE #branchesByAct; DROP TABLE #spread;
    DROP TABLE #rows; DROP TABLE #detector; DROP TABLE #assert; DROP TABLE #find;
    DROP TABLE #cbbranch; DROP TABLE #entassign; DROP TABLE #tempuser_a; DROP TABLE #assignedInst;
    DROP TABLE #realReg;
END
GO
