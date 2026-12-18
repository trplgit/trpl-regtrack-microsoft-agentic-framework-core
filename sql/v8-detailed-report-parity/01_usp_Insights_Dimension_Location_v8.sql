/*===========================================================================
  RegTrack Insights - v8 (2026-12-18): Location counts every figure per due date, as the
  Detailed Report (Kendo_DetailedReport_Details_Pagination_2) does
  Object : dbo.usp_Insights_Dimension_Location
  Base   : the copy live on prod on 2026-12-18 (prod patch 2026-11-23, FIX 1-3 kept)

  Why    : Lumax and UAT checks of 2026-12-18. Due dates and Overdue already matched the Detailed
           Report; these per-location figures did not, because they counted each compliance once,
           or read people from the assignment table instead of the person named on the due date:
  Change : [v8] marks every change. The result sets and their columns are the same as before.
    - #occdr: one row per due date with the Detailed Report's Performer, Reviewer and status.
        Performer = the user in ComplianceScheduleOn.Performerid (a user of this customer, not
        deleted; empty if that user is deleted); if Performerid is empty, the assigned RoleID 3
        user whose name sorts last (the report's MAX(name)). Reviewer the same with RoleID 4.
        Status = newest transaction, mapped with the report's labels.
    - ImprisonmentInstances, ImprisonmentOverdue, CriticalInstances: due dates, not compliances.
    - DistinctPerformers, DistinctReviewers: different names in the Performer and Reviewer
      columns of this location's due dates.
    - ClosureEventsLifetime: this location's due dates that are Closed Timely or Closed Delayed
      (it counted every completed transaction before). ClosureRatio follows.
    - TenantCompletedEvents / TenantOnTimeEvents / TenantOnTimePct: closed due dates in the
      period and the Closed Timely ones among them (lifetime transactions before: 95.4 against
      the report's 94.2 on Lumax).
    - TenantIsOnboarding: customer created less than 365 days before @AsOf. It used the median
      closure ratio, which called Lumax (a customer since 2021) "recently onboarded".
    - Notes: the BA sign-off wording is gone; the counting note says what is now per due date.
  Errors : 51031 and 51032 unchanged. New: 51033 an open due date in the past that the overdue
           function does not hold; 51034 the per-due-date table lost or doubled due dates.
  Rollback: rollback/usp_Insights_Dimension_Location_prod_2026-11-23.sql
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER PROCEDURE dbo.usp_Insights_Dimension_Location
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




    /*===================================================================
      0. PRE-FLIGHT - fail closed before computing anything
    ===================================================================*/
    IF NOT EXISTS (SELECT 1 FROM #entassign)
        THROW 51030, N'SCOPE DENIED - user has no authorised (branch, category) pairs for this tenant. Refusing to compute.', 1;

    EXEC dbo.usp_Insights_AssertStatusCoverage;   -- THROWs on dictionary gap

    /*===================================================================
      1. SCOPED INSTANCE BASE (instance-level - drives everything EXCEPT
         Instances/Overdue/OverduePct, which now come from #occ below)
    ===================================================================*/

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


      IF OBJECT_ID('tempdb..#inst') IS NOT NULL DROP TABLE #inst;
    SELECT
        i.ID                   AS ComplianceInstanceID,
        i.CustomerBranchID     AS BranchID,
        a.ComplianceCategoryId AS CategoryId,
        i.ComplianceID,
        COALESCE(i.Risk, c.RiskType) AS RiskType,   -- [FIX 2 2026-11-23] the instance's own risk wins (Detailed Report: COALESCE(CI.Risk, CM.RiskType))
        c.Imprisonment,
        c.NatureOfCompliance,
        c.ComplianceType,
         c.Frequency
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


    --IF OBJECT_ID('tempdb..#inst') IS NOT NULL DROP TABLE #inst;
    --SELECT
    --    s.ComplianceInstanceID,
    --    s.BranchID,
    --    s.CategoryId,
    --    c.Imprisonment,
    --    c.RiskType,
    --    c.Frequency
    --INTO #inst
    --FROM dbo.tvfInsightsScopedInstances(@UserID, @CustomerID) s
    --JOIN Compliance c ON c.ID = s.ComplianceID;

    CREATE CLUSTERED INDEX IX_inst ON #inst (BranchID, ComplianceInstanceID);

    IF @WindowStart IS NULL OR @WindowEnd IS NULL
        THROW 51032, N'LOCATION DIMENSION - @WindowStart and @WindowEnd are required (resolve the period-picker choice to a concrete date range before calling).', 1;
    IF @WindowEnd <= @WindowStart
        THROW 51032, N'LOCATION DIMENSION - @WindowEnd must be strictly after @WindowStart.', 1;

    /*===================================================================
      1b. OCCURRENCE-LEVEL ACTIVE SCHEDULES [CHANGED 2026-10-01] - one row
          per real due date, never collapsed to DISTINCT ComplianceInstanceID.
          This is what Instances/Overdue/OverduePct are now counted over.
    ===================================================================*/
    IF OBJECT_ID('tempdb..#occ') IS NOT NULL DROP TABLE #occ;
    SELECT
        cso.ID AS ScheduleOnID,
        cso.ComplianceInstanceID,
        i.BranchID,
        cso.ScheduleOn,
        CSO.Performerid
    INTO #occ
    FROM #inst i
    JOIN ComplianceScheduleOn cso ON cso.ComplianceInstanceID = i.ComplianceInstanceID
    WHERE cso.ScheduleOn >= @WindowStart AND cso.ScheduleOn < @WindowEnd
      AND cso.IsActive = 1 AND cso.IsUpcomingNotDeleted = 1   -- [v2] switched-off due dates do not count (RegTrack parity)
      AND EXISTS (SELECT 1                                   -- [FIX 1 2026-11-23] Detailed Report #PartB: the latest-dated transaction
                  FROM ComplianceTransaction t               --   of this due date must exist and carry a status
                  JOIN ComplianceStatus st ON st.ID = t.StatusId   -- that exists in ComplianceStatus
                  WHERE t.ComplianceScheduleOnID = cso.ID
                    AND t.Dated = (SELECT MAX(t2.Dated) FROM ComplianceTransaction t2
                                   WHERE t2.ComplianceScheduleOnID = cso.ID));

    CREATE CLUSTERED INDEX IX_occ ON #occ (BranchID, ScheduleOnID);
    CREATE NONCLUSTERED INDEX IX_occ_inst ON #occ (ComplianceInstanceID);
    -- #inst still narrows to window-active instances.
    -- [v8] Imprisonment, Critical, people and closures are counted per due date from #occdr below.
    DELETE i FROM #inst i
    WHERE NOT EXISTS (SELECT 1 FROM #occ o WHERE o.ComplianceInstanceID = i.ComplianceInstanceID);

    /*===================================================================
      2. OVERDUE - OCCURRENCE-LEVEL [CHANGED 2026-10-01]
         tvfInsightsOverdueSchedules already carries ComplianceScheduleOnID
         per real occurrence - join on that directly, no DISTINCT collapse.
    ===================================================================*/
    IF OBJECT_ID('tempdb..#ovdocc') IS NOT NULL DROP TABLE #ovdocc;
    SELECT DISTINCT o.ComplianceScheduleOnID   -- [v8] prod tvfInsightsLatestStatus repeats a due date once per performer
    INTO #ovdocc
    FROM dbo.tvfInsightsOverdueSchedules(@CustomerID, @AsOf) o
    JOIN #occ x ON x.ScheduleOnID = o.ComplianceScheduleOnID
    WHERE o.ScheduleOn >= @WindowStart AND o.ScheduleOn < @WindowEnd;

    CREATE CLUSTERED INDEX IX_ovdocc ON #ovdocc (ComplianceScheduleOnID);

    /*===================================================================
      2b. [v8] EACH DUE DATE AS THE DETAILED REPORT SHOWS IT
          Kendo_DetailedReport_Details_Pagination_2: #tempUser = users of this customer that are
          not deleted (its IsActive filter is commented out); assignment names pivoted with
          MAX(name) per role; Performerid / Reviewerid on the due date win when present.
    ===================================================================*/
    IF OBJECT_ID('tempdb..#drUser') IS NOT NULL DROP TABLE #drUser;
    SELECT ID, FirstName + ' ' + LastName AS UserName
    INTO #drUser
    FROM [User]
    WHERE CustomerID = @CustomerID AND IsDeleted = 0;
    CREATE UNIQUE CLUSTERED INDEX IX_drUser ON #drUser (ID);

    IF OBJECT_ID('tempdb..#asgPick') IS NOT NULL DROP TABLE #asgPick;
    SELECT z.ComplianceInstanceID, z.RoleID, z.UserID
    INTO #asgPick
    FROM (SELECT ca.ComplianceInstanceID, ca.RoleID, u.ID AS UserID,
                 ROW_NUMBER() OVER (PARTITION BY ca.ComplianceInstanceID, ca.RoleID
                                    ORDER BY u.UserName DESC, u.ID) AS rn
          FROM ComplianceAssignment ca
          JOIN #inst   i ON i.ComplianceInstanceID = ca.ComplianceInstanceID
          JOIN #drUser u ON u.ID = ca.UserID
          WHERE ca.RoleID IN (3, 4)) z
    WHERE z.rn = 1;
    CREATE UNIQUE CLUSTERED INDEX IX_asgPick ON #asgPick (ComplianceInstanceID, RoleID);

    IF OBJECT_ID('tempdb..#occdr') IS NOT NULL DROP TABLE #occdr;
    SELECT x.ScheduleOnID, x.ComplianceInstanceID, x.BranchID, x.ScheduleOn,
           i.Imprisonment, i.RiskType,
           CASE WHEN cso.Performerid IS NULL THEN ap.UserID ELSE pu.ID END AS PerformerUserID,
           CASE WHEN cso.Reviewerid  IS NULL THEN ar.UserID ELSE ru.ID END AS ReviewerUserID,
           CASE
               WHEN v.ComplianceScheduleOnID IS NOT NULL THEN 'Overdue'
               WHEN lt.StatusId = 1 AND CAST(x.ScheduleOn AS DATE) < CAST(@AsOf AS DATE) THEN 'OpenPastDue'  -- must not happen, 51033
               WHEN lt.StatusId = 1                   THEN 'NotYetDue'
               WHEN lt.StatusId IN (2, 3, 11, 16, 18) THEN 'PendingForReview'
               WHEN lt.StatusId IN (6, 8)             THEN 'Rejected'
               WHEN lt.StatusId = 10                  THEN 'InProgress'
               WHEN lt.StatusId = 4                   THEN 'ClosedTimely'
               WHEN lt.StatusId = 5                   THEN 'ClosedDelayed'
               WHEN lt.StatusId IN (7, 9) AND CAST(lt.StatusChangedOn AS DATE) <= CAST(x.ScheduleOn AS DATE) THEN 'ClosedTimely'
               WHEN lt.StatusId IN (7, 9) AND lt.StatusChangedOn IS NOT NULL THEN 'ClosedDelayed'
               WHEN lt.StatusId = 15                  THEN 'NotApplicable'
               WHEN lt.StatusId = 17                  THEN 'NotComplied'
               ELSE 'OtherStatus' END AS Bucket
    INTO #occdr
    FROM #occ x
    JOIN #inst i                  ON i.ComplianceInstanceID = x.ComplianceInstanceID
    JOIN ComplianceScheduleOn cso ON cso.ID = x.ScheduleOnID
    LEFT JOIN #drUser pu          ON pu.ID = cso.Performerid
    LEFT JOIN #drUser ru          ON ru.ID = cso.Reviewerid
    LEFT JOIN #asgPick ap         ON ap.ComplianceInstanceID = x.ComplianceInstanceID AND ap.RoleID = 3
    LEFT JOIN #asgPick ar         ON ar.ComplianceInstanceID = x.ComplianceInstanceID AND ar.RoleID = 4
    LEFT JOIN #ovdocc v           ON v.ComplianceScheduleOnID = x.ScheduleOnID
    CROSS APPLY (SELECT TOP 1 t.StatusId, t.StatusChangedOn
                 FROM ComplianceTransaction t
                 WHERE t.ComplianceScheduleOnID = x.ScheduleOnID
                 ORDER BY t.Dated DESC, t.ID DESC) lt;
    CREATE UNIQUE CLUSTERED INDEX IX_occdr ON #occdr (BranchID, ScheduleOnID);

    IF (SELECT COUNT(*) FROM #occdr) <> (SELECT COUNT(*) FROM #occ)
        THROW 51034, N'LOCATION DIMENSION RECONCILIATION FAILED - the per-due-date table lost or doubled due dates. Refusing to publish.', 1;
    IF EXISTS (SELECT 1 FROM #occdr WHERE Bucket = 'OpenPastDue')
        THROW 51033, N'LOCATION DIMENSION RECONCILIATION FAILED - an open due date in the past is missing from the overdue set. Refusing to publish.', 1;

    /*===================================================================
      3. ASSIGNMENT FACTS (ownership stays per compliance)
    ===================================================================*/


  IF OBJECT_ID('tempdb..#instOwner') IS NOT NULL DROP TABLE #instOwner;
SELECT DISTINCT ca.ComplianceInstanceID
INTO #instOwner
FROM ComplianceAssignment ca
JOIN #inst s ON s.ComplianceInstanceID = ca.ComplianceInstanceID
WHERE ca.RoleID = 3 AND ca.UserID > 0;
CREATE UNIQUE CLUSTERED INDEX IX_io ON #instOwner (ComplianceInstanceID);


IF OBJECT_ID('tempdb..#schedAgg') IS NOT NULL DROP TABLE #schedAgg;
SELECT cso.ComplianceInstanceID,
       COUNT(*) AS ScheduleCount,
       SUM(CASE WHEN cso.Performerid IS NOT NULL AND cso.Performerid <> 0
                THEN 1 ELSE 0 END) AS SchedulesWithPerformer
INTO #schedAgg
FROM #occ cso

GROUP BY cso.ComplianceInstanceID;
CREATE UNIQUE CLUSTERED INDEX IX_sa ON #schedAgg (ComplianceInstanceID);



    --IF OBJECT_ID('tempdb..#ownership') IS NOT NULL DROP TABLE #ownership;
    --SELECT o.ComplianceInstanceID, o.HasInstanceOwner, o.HasScheduleOwner,
    --       o.HasNoSchedules, o.NoInstanceOwner, o.NoOwnerAnywhere, o.OwnerClass
    --INTO #ownership
    --FROM dbo.tvfInsightsOwnership(@UserID, @CustomerID) o;
    --CREATE CLUSTERED INDEX IX_ownership ON #ownership (ComplianceInstanceID);

    IF OBJECT_ID('tempdb..#ownership') IS NOT NULL DROP TABLE #ownership;
SELECT
    s.ComplianceInstanceID,
    CAST(CASE WHEN io.ComplianceInstanceID IS NOT NULL THEN 1 ELSE 0 END AS BIT) AS HasInstanceOwner,
    CAST(CASE WHEN ISNULL(x.SchedulesWithPerformer,0) > 0 THEN 1 ELSE 0 END AS BIT) AS HasScheduleOwner,
    CAST(CASE WHEN ISNULL(x.ScheduleCount,0) = 0 THEN 1 ELSE 0 END AS BIT) AS HasNoSchedules,
    CAST(CASE WHEN io.ComplianceInstanceID IS NULL THEN 1 ELSE 0 END AS BIT) AS NoInstanceOwner,
    CAST(CASE WHEN io.ComplianceInstanceID IS NULL
               AND ISNULL(x.ScheduleCount,0) > 0
               AND ISNULL(x.SchedulesWithPerformer,0) = 0 THEN 1 ELSE 0 END AS BIT) AS NoOwnerAnywhere,
    CASE WHEN io.ComplianceInstanceID IS NOT NULL    THEN 'instance_assigned'
         WHEN ISNULL(x.ScheduleCount,0) = 0          THEN 'no_schedules'
         WHEN ISNULL(x.SchedulesWithPerformer,0) > 0 THEN 'schedule_only'
         ELSE 'unowned' END AS OwnerClass
INTO #ownership
FROM #inst s
LEFT JOIN #instOwner io ON io.ComplianceInstanceID = s.ComplianceInstanceID
LEFT JOIN #schedAgg  x  ON x.ComplianceInstanceID  = s.ComplianceInstanceID;

CREATE UNIQUE CLUSTERED INDEX IX_ownership ON #ownership (ComplianceInstanceID);

    IF OBJECT_ID('tempdb..#owned') IS NOT NULL DROP TABLE #owned;
    SELECT ComplianceInstanceID INTO #owned
    FROM #ownership WHERE HasInstanceOwner = 1;
    CREATE CLUSTERED INDEX IX_owned ON #owned (ComplianceInstanceID);

    -- [v8] Everything per location now comes from #occdr, one row per due date:
    -- people = names in the report's Performer / Reviewer columns; closures = closed due dates.
    IF OBJECT_ID('tempdb..#people') IS NOT NULL DROP TABLE #people;
    SELECT d.BranchID,
           COUNT(DISTINCT d.PerformerUserID) AS Performers,
           COUNT(DISTINCT d.ReviewerUserID)  AS Reviewers,
           SUM(CASE WHEN d.Imprisonment = 1 THEN 1 ELSE 0 END)                        AS ImprisonmentInstances,
           SUM(CASE WHEN d.Imprisonment = 1 AND d.Bucket = 'Overdue' THEN 1 ELSE 0 END) AS ImprisonmentOverdue,
           SUM(CASE WHEN d.RiskType = 3 THEN 1 ELSE 0 END)                             AS CriticalInstances,
           SUM(CASE WHEN d.Bucket IN ('ClosedTimely', 'ClosedDelayed') THEN 1 ELSE 0 END) AS ClosedDueDates,
           SUM(CASE WHEN d.Bucket = 'ClosedTimely' THEN 1 ELSE 0 END)                 AS ClosedTimely
    INTO #people
    FROM #occdr d
    GROUP BY d.BranchID;
    CREATE UNIQUE CLUSTERED INDEX IX_people ON #people (BranchID);

    /*===================================================================
      4. PER-BRANCH ROWS - Instances/Overdue now counted over #occ
         [CHANGED 2026-10-01]; everything else driven from #inst, unchanged.
    ===================================================================*/
    IF OBJECT_ID('tempdb..#rows') IS NOT NULL DROP TABLE #rows;
    CREATE TABLE #rows (
        BranchID              INT            NOT NULL PRIMARY KEY,
        BranchName            NVARCHAR(600)  NULL,
        NodeType              VARCHAR(20)    NULL,
        RootKind              VARCHAR(20)    NULL,
        ApexName              NVARCHAR(600)  NULL,
        StateID               INT            NULL,
        StateName             NVARCHAR(200)  NULL,
        Instances             INT            NOT NULL,
        Overdue               INT            NOT NULL,
        NoInstanceOwner             INT            NOT NULL,
        ImprisonmentInstances INT            NOT NULL,
        ImprisonmentOverdue   INT            NOT NULL,
        CriticalInstances     INT            NOT NULL,
        DistinctPerformers    INT            NOT NULL,
        DistinctReviewers     INT            NOT NULL,
        ClosureEventsLifetime INT            NOT NULL,
        ActiveChildren        INT            NOT NULL,
        OverduePct            DECIMAL(5,1)   NULL,
        NoInstanceOwnerPct          DECIMAL(5,1)   NULL,
        ClosureRatio          DECIMAL(9,2)   NULL,
        OverdueRank           INT            NULL,
        PeerStateOverduePct   DECIMAL(5,1)   NULL,
        VsPeerStateNormPP     DECIMAL(9,2)   NULL,
        Flags                 VARCHAR(200)   NULL
    );

    INSERT #rows (BranchID, BranchName, NodeType, RootKind, ApexName, StateID, StateName, Instances, Overdue,
                  NoInstanceOwner, ImprisonmentInstances, ImprisonmentOverdue, CriticalInstances,
                  DistinctPerformers, DistinctReviewers, ClosureEventsLifetime, ActiveChildren)
    SELECT
        cb.ID, cb.Name, t.NodeType, t.RootKind, t.ApexName, cb.StateID, st.Name,
        COUNT(x.ScheduleOnID),
        SUM(CASE WHEN v.ComplianceScheduleOnID IS NOT NULL THEN 1 ELSE 0 END),
        -- NoInstanceOwner stays instance-level (an ownership property of the obligation, not the
        -- occurrence) - counted once per distinct instance still present in #occ for this branch.
        (SELECT COUNT(DISTINCT i2.ComplianceInstanceID) FROM #inst i2
          WHERE i2.BranchID = cb.ID AND NOT EXISTS (SELECT 1 FROM #owned w2 WHERE w2.ComplianceInstanceID = i2.ComplianceInstanceID)),
        ISNULL(MAX(p.ImprisonmentInstances), 0),   -- [v8] due dates, not compliances
        ISNULL(MAX(p.ImprisonmentOverdue), 0),
        ISNULL(MAX(p.CriticalInstances), 0),
        ISNULL(MAX(p.Performers), 0),
        ISNULL(MAX(p.Reviewers), 0),
        ISNULL(MAX(p.ClosedDueDates), 0),          -- [v8] closed due dates of the period
        (SELECT COUNT(*) FROM CustomerBranch ch WHERE ch.ParentID = cb.ID AND ch.IsDeleted = 0 AND ch.Status = 1)
    FROM CustomerBranch cb
    JOIN dbo.tvfInsightsEntityTree(@CustomerID) t ON t.BranchID = cb.ID
    LEFT JOIN #occ      x  ON x.BranchID = cb.ID
    LEFT JOIN #ovdocc   v  ON v.ComplianceScheduleOnID = x.ScheduleOnID
    LEFT JOIN #people   p  ON p.BranchID = cb.ID
    LEFT JOIN dbo.State  st ON st.ID = cb.StateID
    WHERE cb.CustomerID = @CustomerID AND cb.IsDeleted = 0 AND cb.Status = 1
    GROUP BY cb.ID, cb.Name, t.NodeType, t.RootKind, t.ApexName, cb.StateID, st.Name;

    UPDATE #rows SET
        OverduePct   = CASE WHEN Instances = 0 THEN 0 ELSE 100.0 * Overdue   / Instances END,
        NoInstanceOwnerPct = CASE WHEN Instances = 0 THEN 0 ELSE 100.0 * NoInstanceOwner / Instances END,
        ClosureRatio = CASE WHEN Instances = 0 THEN 0 ELSE 1.0 * ClosureEventsLifetime / Instances END;

    ;WITH r AS (SELECT BranchID, RANK() OVER (ORDER BY OverduePct DESC) AS rk
                FROM #rows WHERE Instances > 0)
    UPDATE #rows SET OverdueRank = r.rk FROM #rows JOIN r ON r.BranchID = #rows.BranchID;

    ;WITH sp AS (
        SELECT BranchID, StateID,
               PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY OverduePct) OVER (PARTITION BY StateID) AS PeerMedian,
               COUNT(*) OVER (PARTITION BY StateID) AS PeerGroupSize
        FROM #rows
        WHERE Instances > 0 AND StateID IS NOT NULL
    )
    UPDATE #rows SET PeerStateOverduePct = sp.PeerMedian
    FROM #rows JOIN sp ON sp.BranchID = #rows.BranchID
    WHERE sp.PeerGroupSize >= 2;

    UPDATE #rows SET VsPeerStateNormPP = OverduePct - PeerStateOverduePct
    WHERE PeerStateOverduePct IS NOT NULL;

    DECLARE @sampleSize INT = (SELECT COUNT(*) FROM #rows WHERE Instances >= 50);
    DECLARE @sampleDegraded BIT = CASE WHEN @sampleSize = 0 THEN 1 ELSE 0 END;

    DECLARE @medianRatio DECIMAL(9,4);
    IF @sampleDegraded = 0
        SELECT TOP 1 @medianRatio = PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY ClosureRatio) OVER ()
        FROM #rows WHERE Instances >= 50;
    ELSE
        SELECT TOP 1 @medianRatio = PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY ClosureRatio) OVER ()
        FROM #rows WHERE Instances > 0;

    SET @medianRatio = ISNULL(@medianRatio, 0);

    DECLARE @hasAnyObligations BIT =
        CASE WHEN EXISTS (SELECT 1 FROM #rows WHERE Instances > 0) THEN 1 ELSE 0 END;

    -- [v8] Onboarding = the customer was created less than a year before @AsOf. The closure ratio
    -- is now closed due dates / due dates of one period, below 1 for every customer with open work.
    DECLARE @tenantIsOnboarding BIT =
        CASE WHEN @hasAnyObligations = 1
              AND EXISTS (SELECT 1 FROM Customer cu
                          WHERE cu.ID = @CustomerID AND cu.CreatedOn > DATEADD(DAY, -365, @AsOf))
             THEN 1 ELSE 0 END;
    DECLARE @artifactThreshold DECIMAL(9,4) = @medianRatio * 0.20;

    UPDATE #rows SET Flags =
        STUFF(
            CASE WHEN @tenantIsOnboarding = 0
                  AND Instances >= 50
                  AND ClosureRatio < @artifactThreshold
                 THEN ',onboarding_artifact' ELSE '' END +
            CASE WHEN Instances > 0 AND (DistinctPerformers <= 1 OR DistinctReviewers <= 1)
                 THEN ',single_point_of_failure' ELSE '' END +
            CASE WHEN NodeType = 'intermediate' THEN ',instances_on_intermediate_node' ELSE '' END +
            CASE WHEN RootKind = 'orphan' THEN ',orphaned_parent_deleted' ELSE '' END +
            CASE WHEN NoInstanceOwnerPct >= 10.0 THEN ',high_no_instance_owner' ELSE '' END +
            CASE WHEN Instances = 0 AND ActiveChildren = 0 THEN ',no_obligations_configured' ELSE '' END +
            CASE WHEN Instances = 0 AND ActiveChildren > 0 THEN ',grouping_node' ELSE '' END
        , 1, 1, '');

    /*===================================================================
      5. CONTROL TOTALS + MANDATORY RECONCILIATION
    ===================================================================*/
    DECLARE @rowSum INT       = (SELECT ISNULL(SUM(Instances),0) FROM #rows);
    DECLARE @scopedTotal INT  = (SELECT COUNT(*) FROM #occ);
    -- [FIX 2026-10-01] ScopedInstances must report DISTINCT instances in scope, not
    -- occurrences. @scopedTotal (from #occ) stays the occurrence-level denominator for
    -- OverduePct/reconciliation (RegTrack parity, verified against Excel) - unchanged.
    -- #inst is already window-narrowed (post-DELETE above), so COUNT(*) here is distinct
    -- ComplianceInstanceID by construction (no DISTINCT needed - #inst has one row per instance).
    DECLARE @scopedInstancesDistinct INT = (SELECT COUNT(*) FROM #inst);

    IF @rowSum <> @scopedTotal
        THROW 51031, N'LOCATION DIMENSION RECONCILIATION FAILED - per-branch sums do not tie to the scoped occurrence total. Refusing to publish.', 1;

    DECLARE @tenantOverduePct DECIMAL(5,1) =
        CASE WHEN @scopedTotal = 0 THEN 0
             ELSE 100.0 * (SELECT COUNT(*) FROM #ovdocc) / @scopedTotal END;

    DECLARE @tenantCompletedEvents INT, @tenantOnTimeEvents INT, @tenantNullTimelinessEvents INT;
    -- [v8] Closed due dates of the period, as the Detailed Report labels them: Closed Timely
    -- against Closed Timely + Closed Delayed. Was: every completed transaction, all time.
    SELECT
        @tenantCompletedEvents      = SUM(ClosedDueDates),
        @tenantOnTimeEvents         = SUM(ClosedTimely),
        @tenantNullTimelinessEvents = 0
    FROM #people;

    SET @tenantCompletedEvents      = ISNULL(@tenantCompletedEvents, 0);
    SET @tenantOnTimeEvents         = ISNULL(@tenantOnTimeEvents, 0);
    SET @tenantNullTimelinessEvents = ISNULL(@tenantNullTimelinessEvents, 0);

    DECLARE @tenantOnTimePct DECIMAL(5,1) =
        CASE WHEN @tenantCompletedEvents = 0 THEN NULL
             ELSE 100.0 * @tenantOnTimeEvents / @tenantCompletedEvents END;

    SELECT
        'control_totals'                       AS ResultSet,
        @scopedInstancesDistinct               AS ScopedInstances,
        @rowSum                                AS SumOfRows,
        CAST(1 AS BIT)                         AS Reconciled,
        (SELECT COUNT(*) FROM #ovdocc)         AS OverdueInstances,
        @tenantOverduePct                      AS TenantOverduePct,
        (SELECT COUNT(*) FROM #rows)           AS BranchesReported,
        (SELECT COUNT(*) FROM CustomerBranch
          WHERE CustomerID = @CustomerID AND IsDeleted = 0 AND Status = 1) AS ActiveBranchesInTenant,
        (SELECT COUNT(*) FROM #rows WHERE Instances = 0)    AS BranchesWithNoObligations,
        (SELECT COUNT(*) FROM #rows WHERE Flags LIKE '%no_obligations_configured%') AS GhostEntities,
        @medianRatio                           AS TenantMedianClosureRatio,
        @tenantIsOnboarding                    AS TenantIsOnboarding,
        @tenantCompletedEvents                 AS TenantCompletedEvents,
        @tenantOnTimeEvents                    AS TenantOnTimeEvents,
        @tenantOnTimePct                       AS TenantOnTimePct,
        (SELECT COUNT(*) FROM #rows WHERE PeerStateOverduePct IS NOT NULL) AS BranchesWithStatePeerNorm,
        (SELECT COUNT(*) FROM #ownership WHERE NoInstanceOwner = 1) AS NoInstanceOwnerInstances,
        (SELECT COUNT(*) FROM #ownership WHERE NoOwnerAnywhere = 1) AS NoOwnerAnywhereInstances,
        (SELECT COUNT(*) FROM #ownership WHERE HasNoSchedules  = 1) AS InstancesWithNoSchedules,
        (SELECT COUNT(*) FROM #ownership o JOIN #inst i ON i.ComplianceInstanceID = o.ComplianceInstanceID
          WHERE o.HasNoSchedules = 1 AND i.Frequency IS NULL)     AS NoSchedules_NoFrequency,
        (SELECT COUNT(*) FROM #ownership o JOIN #inst i ON i.ComplianceInstanceID = o.ComplianceInstanceID
          WHERE o.HasNoSchedules = 1 AND i.Frequency IS NOT NULL) AS NoSchedules_HasFrequency;

    /*===================================================================
      6. ROWS
    ===================================================================*/
    SELECT 'rows' AS ResultSet, * FROM #rows ORDER BY Instances DESC;

    /*===================================================================
      6b. DETECTOR EMISSION POLICY
    ===================================================================*/
    IF OBJECT_ID('tempdb..#detector') IS NOT NULL DROP TABLE #detector;
    CREATE TABLE #detector (
        Detector      VARCHAR(40) PRIMARY KEY,
        Eligible      INT,
        Flagged       INT,
        FlaggedPct    DECIMAL(5,1),
        EmitMode      VARCHAR(12)
    );

    DECLARE @withObl INT = (SELECT COUNT(*) FROM #rows WHERE Instances > 0);
    DECLARE @allBr   INT = (SELECT COUNT(*) FROM #rows);

    INSERT #detector (Detector, Eligible, Flagged)
    SELECT 'onboarding_artifact', @withObl,
           (SELECT COUNT(*) FROM #rows WHERE Flags LIKE '%onboarding_artifact%')
    UNION ALL SELECT 'ghost_entity', @allBr,
           (SELECT COUNT(*) FROM #rows WHERE Flags LIKE '%no_obligations_configured%')
    UNION ALL SELECT 'single_point_of_failure', @withObl,
           (SELECT COUNT(*) FROM #rows WHERE Flags LIKE '%single_point_of_failure%')
    UNION ALL SELECT 'high_no_instance_owner', @withObl,
           (SELECT COUNT(*) FROM #rows WHERE Flags LIKE '%high_no_instance_owner%');

    UPDATE #detector
       SET FlaggedPct = CASE WHEN Eligible = 0 THEN 0 ELSE 100.0 * Flagged / Eligible END;

    UPDATE #detector
       SET EmitMode = CASE WHEN Flagged = 0        THEN 'none'
                           WHEN FlaggedPct > 20.0  THEN 'aggregate'
                           ELSE 'individual' END;

    IF EXISTS (SELECT 1 FROM #detector WHERE Flagged > Eligible)
        THROW 51040, N'DETECTOR CONTRACT VIOLATED - a detector flagged more rows than it declared eligible. Flagged and Eligible must come from the same population. Refusing to emit.', 1;

    SELECT 'detector_policy' AS ResultSet, * FROM #detector;

    /*===================================================================
      7. TYPED ASSERTIONS
    ===================================================================*/
    IF OBJECT_ID('tempdb..#assert') IS NOT NULL DROP TABLE #assert;
    CREATE TABLE #assert (
        AssertionId  VARCHAR(20),
        Metric       VARCHAR(60),
        ScopeLabel   NVARCHAR(300),
        Value        DECIMAL(18,2),
        Rank_        INT NULL,
        OfN          INT NULL,
        ComparatorValue DECIMAL(18,2) NULL,
        VsComparatorPP  DECIMAL(9,2) NULL,
        Direction    VARCHAR(10) NULL,
        Caveat       NVARCHAR(200) NULL
    );

    DECLARE @branchCount INT = (SELECT COUNT(*) FROM #rows);

    INSERT #assert VALUES ('A-TENANT','overdue_pct',N'tenant',@tenantOverduePct,NULL,NULL,NULL,NULL,NULL,NULL);

    DECLARE @rankable INT = (SELECT COUNT(*) FROM #rows WHERE Instances > 0);

    IF @rankable >= 2
    INSERT #assert
    SELECT TOP 1 'A-WORST','overdue_pct',BranchName,OverduePct,OverdueRank,@rankable,
           @tenantOverduePct, OverduePct - @tenantOverduePct,
           CASE WHEN OverduePct > @tenantOverduePct THEN 'worse' ELSE 'better' END, NULL
    FROM #rows WHERE Instances > 0 ORDER BY OverduePct DESC, Instances DESC;

    IF EXISTS (SELECT 1 FROM #rows WHERE ImprisonmentOverdue > 0)
    INSERT #assert
    SELECT TOP 1 'A-WORST-EXPOSURE','imprisonment_overdue_count', BranchName, ImprisonmentOverdue, NULL,
           (SELECT SUM(ImprisonmentOverdue) FROM #rows),
           NULL, NULL, 'worse',
           N'ranked by CONSEQUENCE - count of overdue obligations carrying personal '
         + N'liability, not overdue rate. A higher rate on a smaller, liability-free '
         + N'portfolio is a lesser problem.'
    FROM #rows WHERE ImprisonmentOverdue > 0 ORDER BY ImprisonmentOverdue DESC, Overdue DESC;

    IF EXISTS (SELECT 1 FROM #rows WHERE PeerStateOverduePct IS NOT NULL)
    INSERT #assert
    SELECT TOP 1 'A-PEERSTATE','vs_state_peer_pp', r.BranchName, r.VsPeerStateNormPP, NULL,
           (SELECT COUNT(*) FROM #rows z WHERE z.PeerStateOverduePct IS NOT NULL),
           r.PeerStateOverduePct, r.VsPeerStateNormPP, 'worse',
           N'compared only against this tenant''s own branches in the same state, median basis'
    FROM #rows r
    WHERE r.VsPeerStateNormPP IS NOT NULL
    ORDER BY r.VsPeerStateNormPP DESC, r.Instances DESC;

    INSERT #assert
    SELECT 'A-ONB-' + CAST(ROW_NUMBER() OVER (ORDER BY Instances DESC) AS VARCHAR(5)),
           'closure_ratio', BranchName, ClosureRatio, NULL, NULL,
           NULL, NULL, NULL,
           N'onboarding_artifact: not a top performer - site has not begun operating'
    FROM #rows WHERE Flags LIKE '%onboarding_artifact%';

    IF (SELECT EmitMode FROM #detector WHERE Detector='single_point_of_failure') = 'individual'
        INSERT #assert
        SELECT TOP 5 'A-SPOF-' + CAST(ROW_NUMBER() OVER (ORDER BY Instances DESC) AS VARCHAR(5)),
               'distinct_reviewers', BranchName,
               CASE WHEN DistinctReviewers < DistinctPerformers THEN DistinctReviewers ELSE DistinctPerformers END,
               NULL, NULL, NULL, NULL, NULL, N'single_point_of_failure'
        FROM #rows WHERE Flags LIKE '%single_point_of_failure%' ORDER BY Instances DESC;
    ELSE IF (SELECT EmitMode FROM #detector WHERE Detector='single_point_of_failure') = 'aggregate'
        INSERT #assert
        SELECT 'A-SPOF-AGG','locations_single_point_of_failure',N'tenant',
               Flagged, NULL, Eligible, NULL, FlaggedPct, NULL,
               N'aggregate - thin staffing is a tenant-wide pattern, not per-site exceptions'
        FROM #detector WHERE Detector='single_point_of_failure';

    DECLARE @tenantNoInstanceOwnerPct DECIMAL(5,1) =
        CASE WHEN @scopedTotal = 0 THEN 0
             ELSE 100.0 * (SELECT ISNULL(SUM(NoInstanceOwner),0) FROM #rows) / @scopedTotal END;

    IF (SELECT EmitMode FROM #detector WHERE Detector='high_no_instance_owner') = 'individual'
        INSERT #assert
        SELECT TOP 5 'A-OWN-' + CAST(ROW_NUMBER() OVER (ORDER BY NoInstanceOwner DESC) AS VARCHAR(5)),
               'no_instance_owner_pct', BranchName, NoInstanceOwnerPct, NULL, NULL,
               @tenantNoInstanceOwnerPct, NoInstanceOwnerPct - @tenantNoInstanceOwnerPct, 'worse', NULL
        FROM #rows WHERE Flags LIKE '%high_no_instance_owner%' ORDER BY NoInstanceOwner DESC;
    ELSE IF (SELECT EmitMode FROM #detector WHERE Detector='high_no_instance_owner') = 'aggregate'
        INSERT #assert
        SELECT 'A-OWN-AGG','locations_high_no_instance_owner',N'tenant',
               Flagged, NULL, Eligible, @tenantNoInstanceOwnerPct, FlaggedPct, 'worse',
               N'aggregate - unassigned ownership is a tenant-wide pattern'
        FROM #detector WHERE Detector='high_no_instance_owner';

    IF (SELECT EmitMode FROM #detector WHERE Detector='ghost_entity') = 'individual'
        INSERT #assert
        SELECT 'A-GHOST-' + CAST(ROW_NUMBER() OVER (ORDER BY BranchName) AS VARCHAR(5)),
               'configured_obligations', BranchName, 0, NULL, NULL, NULL, NULL, NULL,
               N'entity exists in the structure with no compliance configured'
        FROM #rows WHERE Flags LIKE '%no_obligations_configured%';
    ELSE IF (SELECT EmitMode FROM #detector WHERE Detector='ghost_entity') = 'aggregate'
        INSERT #assert
        SELECT 'A-GHOST-AGG','locations_without_obligations',N'tenant',
               Flagged, NULL, Eligible, NULL, FlaggedPct, NULL,
               N'aggregate - empty locations are a structural pattern for this tenant, not per-site exceptions'
        FROM #detector WHERE Detector='ghost_entity';

    INSERT #assert
    SELECT 'A-INT-' + CAST(ROW_NUMBER() OVER (ORDER BY Instances DESC) AS VARCHAR(5)),
           'instances_on_intermediate_node', BranchName, Instances, NULL, NULL, NULL, NULL, NULL,
           N'held directly on a non-leaf node'
    FROM #rows WHERE Flags LIKE '%instances_on_intermediate_node%' AND Instances > 0;

    SELECT 'assertions' AS ResultSet, * FROM #assert;

    /*===================================================================
      8. FINDINGS
    ===================================================================*/
    IF OBJECT_ID('tempdb..#find') IS NOT NULL DROP TABLE #find;
    CREATE TABLE #find (
        FindingId VARCHAR(20), Severity VARCHAR(10),
        Headline NVARCHAR(500), AssertionIds VARCHAR(400),
        NarrativeGuard NVARCHAR(300) NULL
    );

    INSERT #find
    SELECT 'F-WORST','high',
           CONCAT(N'', ScopeLabel, N' has the highest overdue rate at ', Value, N'%'),
           'A-WORST,A-TENANT', NULL
    FROM #assert WHERE AssertionId = 'A-WORST' AND Direction = 'worse';

    INSERT #find
    SELECT 'F-PEERSTATE','medium',
           CONCAT(N'', ScopeLabel, N' runs ', Value, N'pp above the median for this tenant''s branches in the same state'),
           'A-PEERSTATE',
           N'Compared only against same-state branches of THIS tenant. Never a cross-tenant or absolute baseline.'
    FROM #assert WHERE AssertionId = 'A-PEERSTATE' AND Value > 0;

    INSERT #find
    SELECT 'F-ONB','info',
           CONCAT(N'', ScopeLabel, N''' s clean record is an onboarding artifact, not performance'),
           AssertionId,
           N'MUST NOT be presented as a top performer. Closed due dates are far below the due dates of the period.'
    FROM #assert WHERE AssertionId LIKE 'A-ONB-%';

    INSERT #find
    SELECT 'F-SPOF','medium',
           CONCAT(N'', ScopeLabel, N' depends on a single person for performance or review'),
           AssertionId, NULL
    FROM #assert WHERE AssertionId LIKE 'A-SPOF-[0-9]%';

    INSERT #find
    SELECT 'F-OWN','high',
           CONCAT(N'', ScopeLabel, N' has ', Value, N'% of obligations with no INSTANCE-LEVEL owner'),
           AssertionId,
           N'NOT "nobody is doing this" - most of these have a performer named on each '
         + N'schedule. They lack an owner on the obligation itself. See NoOwnerAnywhere '
         + N'for the stricter measure.'
    FROM #assert WHERE AssertionId LIKE 'A-OWN-[0-9]%';

    INSERT #find
    SELECT 'F-GHOST','high',
           CONCAT(N'', ScopeLabel, N' is a configured location with NO compliance obligations tracked'),
           AssertionId,
           N'A coverage gap, not a clean record. Do not present as compliant.'
    FROM #assert WHERE AssertionId LIKE 'A-GHOST-[0-9]%';

    INSERT #find
    SELECT 'F-GHOST-AGG','medium',
           CONCAT(N'', CAST(Value AS INT), N' of ', OfN, N' locations (', VsComparatorPP,
                  N'%) have no compliance obligations configured'),
           AssertionId,
           N'Likely a location master of which only a subset is compliance-relevant. '
         + N'Confirm with the tenant before treating as a coverage gap.'
    FROM #assert WHERE AssertionId = 'A-GHOST-AGG';

    INSERT #find
    SELECT 'F-SPOF-AGG','medium',
           CONCAT(N'', CAST(Value AS INT), N' of ', OfN, N' locations (', VsComparatorPP,
                  N'%) depend on a single performer or reviewer'),
           AssertionId, NULL
    FROM #assert WHERE AssertionId='A-SPOF-AGG';

    INSERT #find
    SELECT 'F-OWN-AGG','high',
           CONCAT(N'', CAST(Value AS INT), N' of ', OfN, N' locations (', VsComparatorPP,
                  N'%) have 10%+ of obligations with no INSTANCE-LEVEL owner'),
           AssertionId,
           N'NOT "nobody is doing this" - most have a performer named on each schedule. '
         + N'They lack an owner on the obligation itself.'
    FROM #assert WHERE AssertionId='A-OWN-AGG';

    SELECT 'findings' AS ResultSet, * FROM #find;

    /*===================================================================
      9. DATA QUALITY
    ===================================================================*/
    SELECT 'data_quality' AS ResultSet, Issue,
           CASE Issue
                   WHEN 'window'                               THEN 'ScopedInstances'
                   WHEN 'state_peer_norm_median_vs_mean'       THEN 'PeerStateOverduePct'
                   WHEN 'no_schedules_missing_frequency'       THEN 'NoSchedules_NoFrequency'
                   WHEN 'no_schedules_despite_frequency'       THEN 'NoSchedules_HasFrequency'
                   WHEN 'true_overdue_denominator'             THEN 'TenantOverduePct'
                   WHEN 'ownership_has_two_mechanisms'         THEN 'NoInstanceOwnerPct'
                   WHEN 'flow_metric_drift'                    THEN 'OverduePct'
                   WHEN 'tenant_recently_onboarded'            THEN 'ClosureRatio'
                   WHEN 'degraded_peer_sample'                 THEN 'PeerStateOverduePct'
                   WHEN 'orphaned_entities'                    THEN 'RootKind'
                   WHEN 'occurrence_level_counting'            THEN 'Instances'
                   ELSE NULL END AS AppliesToMetric,
           Detail FROM (
        SELECT 'window' AS Issue,
               CONCAT(N'Scoped to obligations with a scheduled occurrence between ',
                      CONVERT(VARCHAR(10), @WindowStart, 23), N' and ', CONVERT(VARCHAR(10), @WindowEnd, 23),
                      N'. An obligation with no occurrence in this window is excluded entirely, not just its '
                    + N'overdue figures - it will not appear in any row here even if it exists cumulatively.') AS Detail
        UNION ALL
        SELECT 'occurrence_level_counting' AS Issue,
               N'[v8 2026-12-18] Every figure per location counts due dates in the period, as rows of '
             + N'RegTrack''s Detailed Report: Instances, Overdue, ImprisonmentInstances, ImprisonmentOverdue, '
             + N'CriticalInstances, and ClosureEventsLifetime (due dates Closed Timely or Closed Delayed). '
             + N'DistinctPerformers and DistinctReviewers count the different people in the report''s '
             + N'Performer and Reviewer columns for those due dates. A monthly compliance due 3 times in '
             + N'the period counts 3.' AS Detail
        UNION ALL
        SELECT 'state_peer_norm_median_vs_mean' AS Issue,
               N'PeerStateOverduePct is the median overdue rate of this customer''s own locations in the '
             + N'same state. A state with fewer than 2 locations that have due dates gets no comparison.' AS Detail
        UNION ALL
        SELECT 'no_schedules_missing_frequency' AS Issue,
               CONCAT(N'', (SELECT COUNT(*) FROM #ownership o JOIN #inst i ON i.ComplianceInstanceID = o.ComplianceInstanceID
                            WHERE o.HasNoSchedules = 1 AND i.Frequency IS NULL),
                      N' obligation(s) have never generated a schedule because the compliance master '
                    + N'carries NO FREQUENCY - the scheduler has nothing to generate from. This is '
                    + N'MASTER DATA, not a job failure: set Frequency on the compliance records or '
                    + N'deconfigure the obligations. Route to the compliance library team.') AS Detail
        WHERE EXISTS (SELECT 1 FROM #ownership o JOIN #inst i ON i.ComplianceInstanceID = o.ComplianceInstanceID
                      WHERE o.HasNoSchedules = 1 AND i.Frequency IS NULL)
        UNION ALL
        SELECT 'no_schedules_despite_frequency',
               CONCAT(N'', (SELECT COUNT(*) FROM #ownership o JOIN #inst i ON i.ComplianceInstanceID = o.ComplianceInstanceID
                            WHERE o.HasNoSchedules = 1 AND i.Frequency IS NOT NULL),
                      N' obligation(s) have a frequency yet STILL no schedule. This is the genuine '
                    + N'defect - small enough to inspect individually. Investigate before the '
                    + N'frequency backlog above.')
        WHERE EXISTS (SELECT 1 FROM #ownership o JOIN #inst i ON i.ComplianceInstanceID = o.ComplianceInstanceID
                      WHERE o.HasNoSchedules = 1 AND i.Frequency IS NOT NULL)
        UNION ALL
        SELECT 'true_overdue_denominator',
               N'Obligations that cannot generate a schedule cannot be overdue, but they DO count in '
             + N'ScopedInstances. The overdue rate on schedulable work is therefore higher than the '
             + N'headline figure. Quote both, or quote the headline with this caveat attached.'
        WHERE EXISTS (SELECT 1 FROM #ownership WHERE HasNoSchedules = 1)
        UNION ALL
        SELECT 'ownership_has_two_mechanisms',
               N'NoInstanceOwner counts obligations with no ComplianceAssignment row. Many of those DO have '
             + N'a performer named on each schedule (ComplianceScheduleOn.Performerid). NoOwnerAnywhere is '
             + N'the stricter measure. Never present NoInstanceOwner as "nobody is doing this".'
        UNION ALL
        SELECT 'flow_metric_drift' AS Issue,
               N'Overdue is a live figure and moves between runs; stock metrics are stable.' AS Detail
        UNION ALL
        SELECT 'tenant_recently_onboarded',
               N'The customer was set up less than a year ago, so per-location "not yet operating" '
             + N'flags are suppressed as not meaningful.'
        WHERE @tenantIsOnboarding = 1
        UNION ALL
        SELECT 'degraded_peer_sample',
               N'No branch reaches the 50-instance materiality floor, so the peer baseline was '
             + N'computed from all branches with obligations. Peer-relative comparisons on this '
             + N'tenant are weaker than usual and should be stated with less confidence.'
        WHERE @sampleDegraded = 1
        UNION ALL
        SELECT 'orphaned_entities',
               CONCAT(N'', COUNT(*), N' branch(es) sit under a deleted parent and are reported as top-level.')
        FROM #rows WHERE RootKind = 'orphan' HAVING COUNT(*) > 0
        UNION ALL
        SELECT 'instances_on_intermediate_nodes',
               CONCAT(N'', SUM(Instances), N' instance(s) are held directly on non-leaf nodes and are included in the rollup.')
        FROM #rows WHERE NodeType = 'intermediate' HAVING SUM(Instances) > 0
    ) q;

    DROP TABLE #ownership; DROP TABLE #inst; DROP TABLE #occ; DROP TABLE #ovdocc; DROP TABLE #owned; DROP TABLE #people;
    DROP TABLE #occdr; DROP TABLE #asgPick; DROP TABLE #drUser; DROP TABLE #rows; DROP TABLE #assert; DROP TABLE #find;
END
GO
