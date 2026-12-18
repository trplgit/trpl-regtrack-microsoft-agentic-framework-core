/*===========================================================================
  RegTrack Insights - v8 (2026-12-18): Users counts every figure per due date, with the people
  the Detailed Report (Kendo_DetailedReport_Details_Pagination_2) names on each due date
  Object : dbo.usp_Insights_Dimension_Users
  Base   : the copy live on prod on 2026-12-18 (prod patch 2026-11-23, FIX 1-3 kept)

  Why    : Lumax and UAT checks of 2026-12-18. Due dates and Overdue matched; most per-person
           figures did not: people came from Performerid / Reviewerid even when that user is
           deleted, "other role" from the assignment table, and imprisonment, branches, completed
           and timing were counted per compliance or per transaction.
  Change : [v8] marks every change. The result sets and their columns are the same as before.
    - #occdr: one row per due date with the report's Performer, Reviewer and Approver and status.
        Performer = the user in ComplianceScheduleOn.Performerid (a user of this customer, not
        deleted; empty if that user is deleted); if Performerid is empty, the assigned RoleID 3
        user whose name sorts last (the report's MAX(name)). Reviewer: Reviewerid / RoleID 4.
        Approver: Approverid / RoleID 6. Deactivated users are kept, as in the report.
    - PerformerInstances / ReviewerInstances: due dates where the person is in that column.
      OtherRoleInstances: due dates where the person is the Approver and not also the Performer
      or Reviewer. Instances: due dates where the person is in any of the three columns.
    - ImprisonmentInstances, ImprisonmentOverdue, BranchesCovered: over the same due dates.
    - CompletedEvents / OnTimeEvents: the person's due dates as Performer that are Closed Timely
      or Closed Delayed / Closed Timely (was: every completed transaction of any compliance the
      person is assigned to).
    - MedianDaysEarlyLate and its counts: the report's Close Date (StatusChangedOn) minus the
      due date, for those closed due dates (was: the transaction's record date).
    - Concentration (A-CONC): share of due dates held by the ten busiest people.
    - A-SOLEREV / F-SOLEREV removed: every compliance has exactly one reviewer by design, so it
      always read "N of N" (Lumax: 7,678 of 7,678). InstancesWithSoleReviewer is still returned.
  Errors : 51101-51104 unchanged. 51105 new: an open due date in the past that the overdue
           function does not hold. 51106 new: the per-due-date table lost or doubled due dates.
  Rollback: rollback/usp_Insights_Dimension_Users_prod_2026-11-23.sql
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER PROCEDURE dbo.usp_Insights_Dimension_Users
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


    /*-- 0. PRE-FLIGHT --------------------------------------------------*/
    IF NOT EXISTS (SELECT 1 FROM #entassign)
        THROW 51100, N'SCOPE DENIED - user has no authorised (branch, category) pairs for this tenant. Refusing to compute.', 1;

    EXEC dbo.usp_Insights_AssertStatusCoverage;

    /*-- 1. SCOPED INSTANCE BASE ----------------------------------------*/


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


    --IF OBJECT_ID('tempdb..#inst') IS NOT NULL DROP TABLE #inst;
    --SELECT s.ComplianceInstanceID, s.BranchID, s.Imprisonment
    --INTO #inst
    --FROM dbo.tvfInsightsScopedInstances(@UserID, @CustomerID) s;

    CREATE CLUSTERED INDEX IX_inst ON #inst (ComplianceInstanceID);

    IF @WindowStart IS NULL OR @WindowEnd IS NULL
        THROW 51104, N'USERS DIMENSION - @WindowStart and @WindowEnd are required (resolve the period-picker choice to a concrete date range before calling).', 1;
    IF @WindowEnd <= @WindowStart
        THROW 51104, N'USERS DIMENSION - @WindowEnd must be strictly after @WindowStart.', 1;

    /*-- 1b. OCCURRENCE-LEVEL ACTIVE SCHEDULES [CHANGED 2026-10-01] - one row
        per real due date, never collapsed to DISTINCT ComplianceInstanceID.
        This is what Instances/PerformerInstances/ReviewerInstances/Overdue are
        now counted over (section 5 below). ------------------------------- */
    IF OBJECT_ID('tempdb..#occ') IS NOT NULL DROP TABLE #occ;
    SELECT
        cso.ID AS ScheduleOnID,
        cso.ComplianceInstanceID,
        i.BranchID,
        cso.ScheduleOn,
        cso.Performerid,
        cso.Reviewerid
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

    CREATE CLUSTERED INDEX IX_occ ON #occ (ComplianceInstanceID, ScheduleOnID);

    DELETE i FROM #inst i
    WHERE NOT EXISTS (SELECT 1 FROM #occ o WHERE o.ComplianceInstanceID = i.ComplianceInstanceID);

    /*-- 1c. OVERDUE - OCCURRENCE-LEVEL [CHANGED 2026-10-01]
        tvfInsightsOverdueSchedules already carries ComplianceScheduleOnID per
        real occurrence - join on that directly, no DISTINCT collapse. This
        structurally prevents the 2026-09-30 out-of-window overdue leak (an
        occurrence outside the window was never a member of #occ at all). */
    IF OBJECT_ID('tempdb..#ovdocc') IS NOT NULL DROP TABLE #ovdocc;
    SELECT DISTINCT o.ComplianceScheduleOnID   -- [v8] prod tvfInsightsLatestStatus repeats a due date once per performer
    INTO #ovdocc
    FROM dbo.tvfInsightsOverdueSchedules(@CustomerID, @AsOf) o
    JOIN #occ x ON x.ScheduleOnID = o.ComplianceScheduleOnID
    WHERE o.ScheduleOn >= @WindowStart AND o.ScheduleOn < @WindowEnd;

    CREATE CLUSTERED INDEX IX_ovdocc ON #ovdocc (ComplianceScheduleOnID);

    /*  Instance-grain derivative, needed ONLY for ImprisonmentOverdue below,
        which stays instance-level (an instance is overdue if ANY of its
        in-window occurrences is overdue). */
    IF OBJECT_ID('tempdb..#ovdInst') IS NOT NULL DROP TABLE #ovdInst;
    SELECT DISTINCT x.ComplianceInstanceID
    INTO #ovdInst
    FROM #occ x
    JOIN #ovdocc v ON v.ComplianceScheduleOnID = x.ScheduleOnID;
    CREATE CLUSTERED INDEX IX_ovdInst ON #ovdInst (ComplianceInstanceID);

    /*-- 2. ASSIGNMENTS - the grain of this dimension --------------------*/
    IF OBJECT_ID('tempdb..#asg') IS NOT NULL DROP TABLE #asg;
    SELECT DISTINCT ca.UserID, ca.RoleID, ca.ComplianceInstanceID
    INTO #asg
    FROM ComplianceAssignment ca
    JOIN #inst i ON i.ComplianceInstanceID = ca.ComplianceInstanceID
    WHERE ca.UserID > 0;

    CREATE CLUSTERED INDEX IX_asg ON #asg (UserID, ComplianceInstanceID);

    /*-- 2b. [v8] PER-DUE-DATE PEOPLE - see 2c. The v2 note that stood here (Performerid /
        Reviewerid match the Detailed Report, ComplianceAssignment does not) still holds, with two
        corrections found on 2026-12-18: a deleted user in Performerid / Reviewerid shows as empty in
        the report, and when Performerid is empty the report falls back to the assignment. */
    /*-- 2c. [v8] EACH DUE DATE AS THE DETAILED REPORT SHOWS IT ----------
       Kendo_DetailedReport_Details_Pagination_2: #tempUser = users of this customer that are not
       deleted (its IsActive filter is commented out); assignment names pivoted with MAX(name)
       per role; Performerid / Reviewerid / Approverid on the due date win when present - and a
       deleted user there leaves the column empty, it does not fall back to the assignment. */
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
          WHERE ca.RoleID IN (3, 4, 6)) z
    WHERE z.rn = 1;
    CREATE UNIQUE CLUSTERED INDEX IX_asgPick ON #asgPick (ComplianceInstanceID, RoleID);

    IF OBJECT_ID('tempdb..#occdr') IS NOT NULL DROP TABLE #occdr;
    SELECT x.ScheduleOnID, x.ComplianceInstanceID, x.BranchID, x.ScheduleOn,
           i.Imprisonment,
           CASE WHEN cso.Performerid IS NULL THEN ap.UserID ELSE pu.ID END AS PerformerUserID,
           CASE WHEN cso.Reviewerid  IS NULL THEN ar.UserID ELSE ru.ID END AS ReviewerUserID,
           CASE WHEN cso.Approverid  IS NULL THEN aa.UserID ELSE au.ID END AS ApproverUserID,
           lt.StatusChangedOn AS CloseDate,
           CASE
               WHEN v.ComplianceScheduleOnID IS NOT NULL THEN 'Overdue'
               WHEN lt.StatusId = 1 AND CAST(x.ScheduleOn AS DATE) < CAST(@AsOf AS DATE) THEN 'OpenPastDue'  -- must not happen, 51105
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
    LEFT JOIN #drUser au          ON au.ID = cso.Approverid
    LEFT JOIN #asgPick ap         ON ap.ComplianceInstanceID = x.ComplianceInstanceID AND ap.RoleID = 3
    LEFT JOIN #asgPick ar         ON ar.ComplianceInstanceID = x.ComplianceInstanceID AND ar.RoleID = 4
    LEFT JOIN #asgPick aa         ON aa.ComplianceInstanceID = x.ComplianceInstanceID AND aa.RoleID = 6
    LEFT JOIN #ovdocc v           ON v.ComplianceScheduleOnID = x.ScheduleOnID
    CROSS APPLY (SELECT TOP 1 t.StatusId, t.StatusChangedOn
                 FROM ComplianceTransaction t
                 WHERE t.ComplianceScheduleOnID = x.ScheduleOnID
                 ORDER BY t.Dated DESC, t.ID DESC) lt;
    CREATE UNIQUE CLUSTERED INDEX IX_occdr ON #occdr (ScheduleOnID);

    IF (SELECT COUNT(*) FROM #occdr) <> (SELECT COUNT(*) FROM #occ)
        THROW 51106, N'USERS DIMENSION RECONCILIATION FAILED - the per-due-date table lost or doubled due dates. Refusing to publish.', 1;
    IF EXISTS (SELECT 1 FROM #occdr WHERE Bucket = 'OpenPastDue')
        THROW 51105, N'USERS DIMENSION RECONCILIATION FAILED - an open due date in the past is missing from the overdue set. Refusing to publish.', 1;

    -- One row per (person, due date, column). "other" = Approver who is not also Performer/Reviewer.
    IF OBJECT_ID('tempdb..#userOcc') IS NOT NULL DROP TABLE #userOcc;
    SELECT d.PerformerUserID AS UserID, d.ScheduleOnID, 'performer' AS RoleKind
    INTO #userOcc
    FROM #occdr d WHERE d.PerformerUserID IS NOT NULL
    UNION ALL
    SELECT d.ReviewerUserID, d.ScheduleOnID, 'reviewer'
    FROM #occdr d WHERE d.ReviewerUserID IS NOT NULL
    UNION ALL
    SELECT d.ApproverUserID, d.ScheduleOnID, 'other'
    FROM #occdr d
    WHERE d.ApproverUserID IS NOT NULL
      AND d.ApproverUserID <> ISNULL(d.PerformerUserID, -1)
      AND d.ApproverUserID <> ISNULL(d.ReviewerUserID, -1);

    CREATE CLUSTERED INDEX IX_userOcc ON #userOcc (UserID, ScheduleOnID);

    /*-- 3. ON-TIME COMPLETION, PERFORMER ONLY, OWN WORK -----------------
       [v8] The person's due dates as Performer, closed as the Detailed Report labels them:
       Closed Timely + Closed Delayed, and Closed Timely among them. */
    IF OBJECT_ID('tempdb..#quality') IS NOT NULL DROP TABLE #quality;
    SELECT d.PerformerUserID AS UserID,
           COUNT(*)                                                     AS CompletedEvents,
           SUM(CASE WHEN d.Bucket = 'ClosedTimely' THEN 1 ELSE 0 END)   AS OnTimeEvents
    INTO #quality
    FROM #occdr d
    WHERE d.PerformerUserID IS NOT NULL AND d.Bucket IN ('ClosedTimely', 'ClosedDelayed')
    GROUP BY d.PerformerUserID;

    /*-- 3b. COMPLETION TIMING - HOW early/late, not just whether ---------
       [v8] The report's Close Date (StatusChangedOn) minus the due date, for the same closed due
       dates. Gaps over 365 days are still left out of the median and counted. */
    IF OBJECT_ID('tempdb..#timing') IS NOT NULL DROP TABLE #timing;
    SELECT d.PerformerUserID AS UserID,
           DATEDIFF(day, CAST(d.ScheduleOn AS DATE), CAST(d.CloseDate AS DATE)) AS DaysLate
    INTO #timing
    FROM #occdr d
    WHERE d.PerformerUserID IS NOT NULL AND d.Bucket IN ('ClosedTimely', 'ClosedDelayed')
      AND d.CloseDate IS NOT NULL;

    DECLARE @timingOutliersExcluded INT = (SELECT COUNT(*) FROM #timing WHERE ABS(DaysLate) > 365);

    IF OBJECT_ID('tempdb..#medtiming') IS NOT NULL DROP TABLE #medtiming;
    SELECT DISTINCT UserID,
           CAST(PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY CAST(DaysLate AS FLOAT))
                OVER (PARTITION BY UserID) AS DECIMAL(9,1)) AS MedianDaysEarlyLate,
           COUNT(*) OVER (PARTITION BY UserID) AS TimingSampleSize,
           SUM(CASE WHEN DaysLate < 0 THEN 1 ELSE 0 END) OVER (PARTITION BY UserID) AS EarlyCount,
           SUM(CASE WHEN DaysLate > 0 THEN 1 ELSE 0 END) OVER (PARTITION BY UserID) AS LateCount,
           SUM(CASE WHEN DaysLate = 0 THEN 1 ELSE 0 END) OVER (PARTITION BY UserID) AS OnTimeCount
    INTO #medtiming
    FROM #timing
    WHERE ABS(DaysLate) <= 365;

    DECLARE @tenantMedianDaysEarlyLate DECIMAL(9,1) = (
        SELECT TOP 1 CAST(PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY CAST(DaysLate AS FLOAT)) OVER () AS DECIMAL(9,1))
        FROM #timing WHERE ABS(DaysLate) <= 365);

    /*-- 4. ENGAGEMENT - 12-month login window, keyed by EMAIL -----------*/
    IF OBJECT_ID('tempdb..#login') IS NOT NULL DROP TABLE #login;
    SELECT u.ID AS UserID, COUNT(l.ID) AS Logins12m
    INTO #login
    FROM [User] u
    LEFT JOIN UserLoginTrack l
           ON l.Email = u.Email
          AND l.LoginDate >= DATEADD(MONTH, -12, @AsOf)
          AND l.LoginDate <  @AsOf
    WHERE u.CustomerID = @CustomerID AND u.IsDeleted = 0
    GROUP BY u.ID;

    /*-- 5. ROWS - one per user holding assignments [CHANGED 2026-10-01]

       Occurrence-grain facts (Instances/PerformerInstances/ReviewerInstances/
       OtherRoleInstances/Overdue, from #userOcc) and instance-grain facts
       (ImprisonmentInstances/ImprisonmentOverdue/BranchesCovered, from #asg/
       #inst) are aggregated in TWO separate pre-aggregated queries, each
       already 1-row-per-user before the join - joining #userOcc (many rows per
       instance) and #inst (one row per instance) in a single GROUP BY would
       fan the instance-level counts out by however many occurrences each
       instance has, silently inflating them (same trap as Entity's #direct). */
    IF OBJECT_ID('tempdb..#rowsOcc') IS NOT NULL DROP TABLE #rowsOcc;
    SELECT
        uo.UserID,
        COUNT(DISTINCT uo.ScheduleOnID)                                                  AS Instances,
        COUNT(DISTINCT CASE WHEN uo.RoleKind = 'performer' THEN uo.ScheduleOnID END)      AS PerformerInstances,
        COUNT(DISTINCT CASE WHEN uo.RoleKind = 'reviewer' THEN uo.ScheduleOnID END)       AS ReviewerInstances,
        COUNT(DISTINCT CASE WHEN uo.RoleKind = 'other' THEN uo.ScheduleOnID END)          AS OtherRoleInstances,
        COUNT(DISTINCT CASE WHEN v.ComplianceScheduleOnID IS NOT NULL THEN uo.ScheduleOnID END) AS Overdue
    INTO #rowsOcc
    FROM #userOcc uo
    LEFT JOIN #ovdocc v ON v.ComplianceScheduleOnID = uo.ScheduleOnID
    GROUP BY uo.UserID;

    IF OBJECT_ID('tempdb..#rowsInst') IS NOT NULL DROP TABLE #rowsInst;
    -- [v8] Over the person's own due dates (any column), not the compliances assigned to them.
    SELECT
        uo.UserID,
        COUNT(DISTINCT CASE WHEN d.Imprisonment = 1 THEN d.ScheduleOnID END)                        AS ImprisonmentInstances,
        COUNT(DISTINCT CASE WHEN d.Imprisonment = 1 AND d.Bucket = 'Overdue' THEN d.ScheduleOnID END) AS ImprisonmentOverdue,
        COUNT(DISTINCT d.BranchID)                                                                  AS BranchesCovered
    INTO #rowsInst
    FROM #userOcc uo
    JOIN #occdr d ON d.ScheduleOnID = uo.ScheduleOnID
    GROUP BY uo.UserID;

    IF OBJECT_ID('tempdb..#rows') IS NOT NULL DROP TABLE #rows;
    CREATE TABLE #rows (
        UserID                BIGINT         NOT NULL PRIMARY KEY,
        UserName              NVARCHAR(300)  NULL,
        IsActive              BIT            NULL,
        Instances             INT            NOT NULL,   -- [CHANGED 2026-10-01] distinct OCCURRENCES held, any role
        PerformerInstances    INT            NOT NULL,
        ReviewerInstances     INT            NOT NULL,
        OtherRoleInstances    INT            NOT NULL,   -- [TRAP] RoleID outside {3,4} - e.g. RoleID 6, seen live on
                                                           -- tenant 1403, not yet in DIMENSION_SPECS.md. Never blended
                                                           -- into Performer/Reviewer - surfaced separately so an
                                                           -- undocumented role cannot silently vanish into a total.
        Overdue               INT            NOT NULL,
        OverduePct            DECIMAL(5,1)   NULL,
        ImprisonmentInstances INT            NOT NULL,
        ImprisonmentOverdue   INT            NOT NULL,   -- [ADDED 2026-09-13] consequence ranking
        BranchesCovered       INT            NOT NULL,
        Logins12m             INT            NOT NULL,
        EngagementBand        VARCHAR(20)    NULL,
        CompletedEvents       INT            NOT NULL,
        OnTimeEvents          INT            NOT NULL,
        OnTimePct             DECIMAL(5,1)   NULL,
        QuadrantOverlay       VARCHAR(30)    NULL,
        MedianDaysEarlyLate   DECIMAL(9,1)   NULL,   -- NULL = no qualifying completed event (never 0 - 0 is a real "right on the day")
        TimingSampleSize      INT            NULL,   -- how many completed events the median above is drawn from
        EarlyCount            INT            NULL,
        LateCount             INT            NULL,
        OnTimeCount           INT            NULL,   -- DaysLate = 0 exactly - NOT the same population/definition as OnTimeEvents above
        EarlyPct              DECIMAL(5,1)   NULL,   -- date-based (DaysLate < 0) - NOT the same as OnTimePct, which is status-based
        Flags                 VARCHAR(200)   NULL
    );

    INSERT #rows (UserID, UserName, IsActive, Instances, PerformerInstances, ReviewerInstances,
                  OtherRoleInstances, Overdue, ImprisonmentInstances, ImprisonmentOverdue, BranchesCovered, Logins12m,
                  CompletedEvents, OnTimeEvents)
    SELECT
        ro.UserID,
        LTRIM(RTRIM(CONCAT(u.FirstName, N' ', u.LastName))),
        u.IsActive,
        ro.Instances, ro.PerformerInstances, ro.ReviewerInstances, ro.OtherRoleInstances, ro.Overdue,
        ISNULL(ri.ImprisonmentInstances, 0), ISNULL(ri.ImprisonmentOverdue, 0), ISNULL(ri.BranchesCovered, 0),
        ISNULL(lg.Logins12m, 0),
        ISNULL(q.CompletedEvents, 0),
        ISNULL(q.OnTimeEvents, 0)
    FROM #rowsOcc ro
    LEFT JOIN #rowsInst ri ON ri.UserID = ro.UserID
    LEFT JOIN [User] u     ON u.ID = ro.UserID
    LEFT JOIN #login lg    ON lg.UserID = ro.UserID
    LEFT JOIN #quality q   ON q.UserID = ro.UserID;

    /*-- 6. RECONCILIATION [RE-GRADED 2026-10-01] ------------------------
       [TRAP] A GUARD THAT CANNOT FAIL IS NOT A GUARD.
       @unassigned is DEFINED as @scopedInstancesDistinct - @assignedUnion, so
       testing "@assignedUnion + @unassigned = @scopedInstancesDistinct" is an
       algebraic identity, and #asg is INNER JOINed to #inst so
       "@unassigned < 0" is unreachable too. Both look like reconciliation and
       neither can ever fire. The checks below count from an INDEPENDENT
       direction - from the instance side rather than the assignment side -
       so a fan-out or a scope leak actually shows up as a disagreement
       between two counts.

       @scopedTotal is now the OCCURRENCE total (from #occ) - the quantity
       Instances/Overdue in #rows are actually counted against, same
       convention as the other 6 dims. @scopedInstancesDistinct (from #inst,
       window-narrowed) is the DISTINCT instance count and feeds ONLY
       ScopedInstances/AssignedInstancesDistinct/UnassignedInstances below -
       it must never be used as a ratio denominator against Instances, that
       would mix grains (the exact bug this whole fix set out to correct). */
    DECLARE @scopedTotal   INT = (SELECT COUNT(*) FROM #occ);
    DECLARE @scopedInstancesDistinct INT = (SELECT COUNT(*) FROM #inst);
    DECLARE @assignedUnion INT = (SELECT COUNT(DISTINCT ComplianceInstanceID) FROM #asg);
    DECLARE @unassigned    INT = @scopedInstancesDistinct - @assignedUnion;
    DECLARE @rowSum        INT = (SELECT ISNULL(SUM(Instances),0) FROM #rows);
    DECLARE @assignedOccUnion INT = (SELECT COUNT(DISTINCT ScheduleOnID) FROM #userOcc);

    /*  Same quantity (@assignedUnion), counted from #inst instead of #asg.
        Purely instance-grain both sides - unaffected by what grain
        #rows.Instances uses, so this check is UNCHANGED from the prior
        version. */
    DECLARE @assignedViaInst INT = (
        SELECT COUNT(*) FROM #inst i
        WHERE EXISTS (SELECT 1 FROM #asg a WHERE a.ComplianceInstanceID = i.ComplianceInstanceID));

    IF @assignedViaInst <> @assignedUnion
        THROW 51101, N'USERS DIMENSION RECONCILIATION FAILED - the distinct-instance union counted from the assignment side disagrees with the count from the instance side. A join is fanning out or an out-of-scope assignment has leaked in. Refusing to pub
lish.', 1;

    /*  No single user can hold more distinct occurrences than exist in the
        OCCURRENCE union of every assigned occurrence (@assignedOccUnion).
        [RE-GRADED 2026-10-01] This used to compare against @assignedUnion
        (instance-grain) because Instances was instance-grain; now that
        Instances counts occurrences, the comparator must too, or a tenant
        whose obligations recur often inside the window would trip this
        falsely even with nothing wrong. Same protective intent as before:
        this is what actually catches the 155% class of bug at the row grain. */
    IF EXISTS (SELECT 1 FROM #rows WHERE Instances > @assignedOccUnion)
        THROW 51102, N'USERS DIMENSION RECONCILIATION FAILED - a user row claims more distinct occurrences than the whole assigned occurrence union contains. A join is fanning out. Refusing to publish.', 1;

    /*  Every assigned occurrence appears in at least one user row, so the sum
        of per-user occurrence counts must be at least the occurrence union.
        Less means rows were lost. [RE-GRADED 2026-10-01], same reasoning as
        51102 above. */
    IF @rowSum < @assignedOccUnion
        THROW 51103, N'USERS DIMENSION RECONCILIATION FAILED - the sum of per-user occurrence counts is below the distinct-occurrence union, so assigned occurrences are missing from the rows. Refusing to publish.', 1;

    DECLARE @hasAnyObligations BIT = CASE WHEN @scopedTotal > 0 THEN 1 ELSE 0 END;
    DECLARE @tenantOverduePct DECIMAL(5,1) =
        CASE WHEN @scopedTotal = 0 THEN 0 ELSE 100.0 * (SELECT COUNT(*) FROM #ovdocc) / @scopedTotal END;

    UPDATE #rows SET
        OverduePct = CASE WHEN Instances = 0 THEN 0 ELSE 100.0 * Overdue / Instances END,
        OnTimePct  = CASE WHEN CompletedEvents = 0 THEN NULL
                          ELSE 100.0 * OnTimeEvents / CompletedEvents END,
        EngagementBand = CASE WHEN Logins12m >= 100 THEN 'power'
                              WHEN Logins12m >= 26  THEN 'frequent'
                              WHEN Logins12m >= 6   THEN 'moderate'
                              WHEN Logins12m >= 1   THEN 'seldom'
                              ELSE 'never' END;

    /*  MedianDaysEarlyLate stays NULL for a user with zero qualifying events -
        never defaulted to 0, which would misreport them as "always on the day". */
    UPDATE r SET
        r.MedianDaysEarlyLate = mt.MedianDaysEarlyLate,
        r.TimingSampleSize    = mt.TimingSampleSize,
        r.EarlyCount          = mt.EarlyCount,
        r.LateCount           = mt.LateCount,
        r.OnTimeCount         = mt.OnTimeCount,
        r.EarlyPct            = CASE WHEN mt.TimingSampleSize = 0 THEN NULL
                                      ELSE 100.0 * mt.EarlyCount / mt.TimingSampleSize END
    FROM #rows r
    JOIN #medtiming mt ON mt.UserID = r.UserID;

    /*  The 2x2 overlay. Engagement on one axis, quality on the other - the
        third cell (disengaged but current) is the dependency risk that login
        frequency alone can never find. Users with no completed work have no
        quality reading and are left unclassified rather than assumed.      */
    DECLARE @medianOnTime DECIMAL(5,1) =
        (SELECT TOP 1 PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY OnTimePct) OVER ()
         FROM #rows WHERE OnTimePct IS NOT NULL);

    UPDATE #rows SET QuadrantOverlay =
        CASE WHEN OnTimePct IS NULL OR @medianOnTime IS NULL THEN NULL
             WHEN EngagementBand IN ('power','frequent') AND OnTimePct >= @medianOnTime THEN 'engaged_quality'
             WHEN EngagementBand IN ('power','frequent') AND OnTimePct <  @medianOnTime THEN 'engaged_slipping'
             WHEN OnTimePct >= @medianOnTime THEN 'disengaged_current'
             ELSE 'disengaged_slipping' END;

    /*-- 7. DETECTIONS ---------------------------------------------------*/
    DECLARE @medianLoad DECIMAL(9,2) =
        (SELECT TOP 1 PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY CAST(PerformerInstances AS FLOAT)) OVER ()
         FROM #rows WHERE PerformerInstances > 0);

    UPDATE #rows SET Flags =
        STUFF(
            CASE WHEN @hasAnyObligations = 1 AND Instances > 0 AND Logins12m = 0
                 THEN ',never_logged_in_holding_assignments' ELSE '' END +
            CASE WHEN @hasAnyObligations = 1 AND Instances > 0 AND IsActive = 0
                 THEN ',deactivated_holding_work' ELSE '' END +
            /*  Peer-relative: three times this tenant's own median performer load,
                never an absolute count - load varies by an order of magnitude
                between tenants. */
            CASE WHEN @hasAnyObligations = 1 AND @medianLoad IS NOT NULL AND @medianLoad > 0
                  AND PerformerInstances > @medianLoad * 3
                 THEN ',overloaded_performer' ELSE '' END +
            CASE WHEN @hasAnyObligations = 1 AND ReviewerInstances > 0
                  AND PerformerInstances = 0
                 THEN ',review_only_user' ELSE '' END
        , 1, 1, '');

    /*  single_reviewer_dependency is an INSTANCE-level fact, not a user-level
        one: instances whose only reviewer is one person. Counted as a tenant
        figure so it cannot be double-counted across users. Stays
        instance-grain (#asg) - unaffected by today's conversion. */
    DECLARE @soleReviewerInstances INT = (
        SELECT COUNT(*) FROM (
            SELECT a.ComplianceInstanceID
            FROM #asg a WHERE a.RoleID = 4
            GROUP BY a.ComplianceInstanceID
            HAVING COUNT(DISTINCT a.UserID) = 1) x);

    SELECT
        'control_totals'              AS ResultSet,
        @scopedInstancesDistinct      AS ScopedInstances,
        @scopedTotal                  AS ScopedOccurrences,
        @assignedUnion                AS AssignedInstancesDistinct,
        @assignedOccUnion             AS AssignedOccurrencesDistinct,
        CAST(1 AS BIT)                AS Reconciled,
        @unassigned                   AS UnassignedInstances,
        (SELECT COUNT(*) FROM #ovdocc) AS OverdueInstances,
@tenantOverduePct             AS TenantOverduePct,
        (SELECT COUNT(*) FROM #rows)  AS UsersReported,
        @rowSum                       AS SumOfPerUserInstances,
        @medianOnTime                 AS TenantMedianOnTimePct,
        @medianLoad                   AS TenantMedianPerformerLoad,
        @soleReviewerInstances        AS InstancesWithSoleReviewer,
        @tenantMedianDaysEarlyLate    AS TenantMedianDaysEarlyLate,
        @timingOutliersExcluded       AS TimingOutliersExcluded;

    SELECT 'rows' AS ResultSet, * FROM #rows ORDER BY Instances DESC;

    /*-- 8. EMISSION POLICY ---------------------------------------------*/
    IF OBJECT_ID('tempdb..#detector') IS NOT NULL DROP TABLE #detector;
    CREATE TABLE #detector (
        Detector VARCHAR(40) PRIMARY KEY, Eligible INT, Flagged INT,
        FlaggedPct DECIMAL(5,1), EmitMode VARCHAR(12));

    DECLARE @allUsers INT = (SELECT COUNT(*) FROM #rows);

    INSERT #detector (Detector, Eligible, Flagged)
    SELECT 'never_logged_in_holding_assignments', @allUsers,
           (SELECT COUNT(*) FROM #rows WHERE Flags LIKE '%never_logged_in_holding_assignments%')
    UNION ALL SELECT 'deactivated_holding_work', @allUsers,
           (SELECT COUNT(*) FROM #rows WHERE Flags LIKE '%deactivated_holding_work%')
    UNION ALL SELECT 'overloaded_performer', @allUsers,
           (SELECT COUNT(*) FROM #rows WHERE Flags LIKE '%overloaded_performer%');

    UPDATE #detector SET FlaggedPct = CASE WHEN Eligible = 0 THEN 0 ELSE 100.0 * Flagged / Eligible END;
    UPDATE #detector
       SET EmitMode = CASE WHEN Flagged = 0        THEN 'none'
                           WHEN Eligible <= 5      THEN 'individual'
                           WHEN FlaggedPct > 20.0  THEN 'aggregate'
                           ELSE 'individual' END;

    IF EXISTS (SELECT 1 FROM #detector WHERE Flagged > Eligible)
        THROW 51040, N'DETECTOR CONTRACT VIOLATED - a detector flagged more rows than it declared eligible. Flagged and Eligible must come from the same population. Refusing to emit.', 1;

    SELECT 'detector_policy' AS ResultSet, * FROM #detector;

    /*-- 9. ASSERTIONS ---------------------------------------------------*/
    IF OBJECT_ID('tempdb..#assert') IS NOT NULL DROP TABLE #assert;
    CREATE TABLE #assert (
        AssertionId VARCHAR(20), Metric VARCHAR(60), ScopeLabel NVARCHAR(500),
        Value DECIMAL(18,2), Rank_ INT NULL, OfN INT NULL,
        ComparatorValue DECIMAL(18,2) NULL, VsComparatorPP DECIMAL(9,2) NULL,
        Direction VARCHAR(10) NULL, Caveat NVARCHAR(500) NULL);

    INSERT #assert VALUES ('A-TENANT','overdue_pct',N'tenant',@tenantOverduePct,NULL,NULL,NULL,NULL,NULL,NULL);

    /*  CONCENTRATION - the 155% trap. Distinct due dates held by the top ten
        people by load, over every due date naming someone. Never a sum of per-user counts.
        [v8 2026-12-18] Due-date grain, like the rest of this procedure. */
    -- [v8] Due dates, like every other figure here: distinct due dates held by the ten busiest
    -- people, over every due date that names someone.
    IF @assignedOccUnion > 0
    BEGIN
        DECLARE @top10Union INT = (
            SELECT COUNT(DISTINCT uo.ScheduleOnID)
            FROM #userOcc uo
            WHERE uo.UserID IN (SELECT TOP 10 r10.UserID FROM #rows r10 ORDER BY r10.Instances DESC, r10.UserID));

        INSERT #assert
        VALUES ('A-CONC','top10_share_of_assigned_pct',N'tenant',
                CAST(100.0 * @top10Union / @assignedOccUnion AS DECIMAL(5,1)),
                NULL, @assignedOccUnion, NULL, NULL, NULL,
                N'distinct due dates, not a sum of per-user counts - summing double-counts paired performer/reviewer work');
    END

    /*  ENGAGEMENT BANDS - facet B1. The caveat is MANDATORY on every band
        assertion. Never-login users showed the LOWEST overdue rate on the
        reference tenant because they are nominal reviewers, not because they
        are the best compliers. */
    INSERT #assert
    SELECT 'A-BAND-' + CAST(ROW_NUMBER() OVER (ORDER BY MIN(Logins12m) DESC) AS VARCHAR(5)),
           'overdue_pct', CONCAT(N'engagement band: ', EngagementBand),
           CAST(CASE WHEN SUM(Instances) = 0 THEN 0
                     ELSE 100.0 * SUM(Overdue) / SUM(Instances) END AS DECIMAL(5,1)),
           NULL, COUNT(*), @tenantOverduePct, NULL, NULL,
           N'confounded_by_role_mix: login frequency measures ENGAGEMENT, not compliance quality. Low overdue in a disengaged band reflects nominal reviewer roles on work others keep current.'
    FROM #rows WHERE @hasAnyObligations = 1
    GROUP BY EngagementBand;

    /*  DEPENDENCY RISK - the cell login frequency alone cannot find. */
    IF EXISTS (SELECT 1 FROM #rows WHERE QuadrantOverlay = 'disengaged_current')
    INSERT #assert
    SELECT 'A-DEPEND','users_disengaged_but_current',N'tenant',
           COUNT(*), NULL, @allUsers, NULL, NULL, NULL,
           N'dependency_risk: current work held by users who are not present. Not a performance verdict - a continuity one.'
    FROM #rows WHERE QuadrantOverlay = 'disengaged_current';

    IF (SELECT EmitMode FROM #detector WHERE Detector='deactivated_holding_work') = 'individual'
        INSERT #assert
        SELECT TOP 5 'A-DEACT-' + CAST(ROW_NUMBER() OVER (ORDER BY Instances DESC) AS VARCHAR(5)),
               'instances_held', UserName, Instances, NULL, NULL, NULL, NULL, NULL,
               N'deactivated_holding_work: account is deactivated but still holds live assignments'
        FROM #rows WHERE Flags LIKE '%deactivated_holding_work%' ORDER BY Instances DESC;
    ELSE IF (SELECT EmitMode FROM #detector WHERE Detector='deactivated_holding_work') = 'aggregate'
        INSERT #assert
        SELECT 'A-DEACT-AGG','deactivated_users_holding_work',N'tenant',
               Flagged, NULL, Eligible, NULL, FlaggedPct, 'worse',
               N'aggregate - deactivated accounts holding live work is a tenant-wide provisioning pattern'
        FROM #detector WHERE Detector='deactivated_holding_work';

    IF (SELECT EmitMode FROM #detector WHERE Detector='overloaded_performer') = 'individual'
        INSERT #assert
        SELECT TOP 5 'A-LOAD-' + CAST(ROW_NUMBER() OVER (ORDER BY PerformerInstances DESC) AS VARCHAR(5)),
               'performer_instances', UserName, PerformerInstances, NULL, NULL,
               @medianLoad, PerformerInstances - @medianLoad, 'worse',
               N'overloaded_performer: measured against this tenant''s own median performer load'
        FROM #rows WHERE Flags LIKE '%overloaded_performer%' ORDER BY PerformerInstances DESC;
    ELSE IF (SELECT EmitMode FROM #detector WHERE Detector='overloaded_performer') = 'aggregate'
        INSERT #assert
        SELECT 'A-LOAD-AGG','overloaded_performers',N'tenant',
               Flagged, NULL, Eligible, @medianLoad, FlaggedPct, 'worse',
               N'aggregate - load is concentrated across many users, not a handful'
        FROM #detector WHERE Detector='overloaded_performer';

    -- [v8] A-SOLEREV removed: one reviewer per compliance is how RegTrack is set up, so the
    -- figure is always "N of N" and says nothing. InstancesWithSoleReviewer stays in control_totals.


    /*  [ADDED 2026-09-13] CONSEQUENCE, not rate. See the note in sql/05: on a
        live pilot the rate-ranked finding put a 69-obligation area with ZERO
        imprisonment exposure at rank 1. Both assertions are emitted; the
        composition layer chooses. Emitted only where exposure exists to rank. */
    IF EXISTS (SELECT 1 FROM #rows WHERE ImprisonmentOverdue > 0)
    INSERT #assert
    SELECT TOP 1 'A-WORST-USER-EXP','imprisonment_overdue_count', UserName, ImprisonmentOverdue, NULL,
           (SELECT SUM(ImprisonmentOverdue) FROM #rows), NULL, NULL, 'worse',
           N'ranked by CONSEQUENCE - overdue obligations carrying personal liability - not by '
         + N'rate or by load. A user holding many low-consequence items is a capacity question; '
         + N'this is a liability one.'
    FROM #rows WHERE ImprisonmentOverdue > 0 ORDER BY ImprisonmentOverdue DESC, Overdue DESC;

    SELECT 'assertions' AS ResultSet, * FROM #assert;

    /*-- 10. FINDINGS ----------------------------------------------------*/
    IF OBJECT_ID('tempdb..#find') IS NOT NULL DROP TABLE #find;
    CREATE TABLE #find (FindingId VARCHAR(20), Severity VARCHAR(10),
        Headline NVARCHAR(1000), AssertionIds VARCHAR(400), NarrativeGuard NVARCHAR(500) NULL);

    INSERT #find
    SELECT 'F-CONC','medium',
           CONCAT(N'The ten busiest users hold ', Value, N'% of all assigned obligations'),
           AssertionId,
           N'This is a distinct-instance union. Do not add per-user counts together - that double-counts paired performer/reviewer work and can exceed 100%.'
    FROM #assert WHERE AssertionId = 'A-CONC';

    INSERT #find
    SELECT 'F-DEPEND','high',
           CONCAT(N'', CAST(Value AS INT), N' user(s) hold work that is current but are not logging in'),
           'A-DEPEND',
           N'MUST NOT be presented as good performance. This is a continuity risk: live obligations are assigned to people who are not present. Someone else is carrying them.'
    FROM #assert WHERE AssertionId = 'A-DEPEND';

    INSERT #find
    SELECT 'F-DEACT','high',
           CONCAT(N'', ScopeLabel, N' is deactivated but still holds ', CAST(Value AS INT), N' live obligation(s)'),
           AssertionId,
           N'The account is disabled; the work is not. Do not report this as resolved.'
    FROM #assert WHERE AssertionId LIKE 'A-DEACT-[0-9]%';

    INSERT #find
    SELECT 'F-DEACT-AGG','high',
           CONCAT(N'', CAST(Value AS INT), N' of ', OfN, N' users (', VsComparatorPP,
                  N'%) are deactivated but still hold live obligations'),
           AssertionId, NULL
    FROM #assert WHERE AssertionId = 'A-DEACT-AGG';

    INSERT #find
    SELECT 'F-LOAD','medium',
           CONCAT(N'', ScopeLabel, N' performs ', CAST(Value AS INT),
                  N' obligations, against a tenant median of ', CAST(ComparatorValue AS INT)),
           AssertionId, NULL
    FROM #assert WHERE AssertionId LIKE 'A-LOAD-[0-9]%';

    INSERT #find
    SELECT 'F-LOAD-AGG','medium',
           CONCAT(N'', CAST(Value AS INT), N' of ', OfN, N' users (', VsComparatorPP,
                  N'%) carry more than three times the median performer load'),
           AssertionId, NULL
    FROM #assert WHERE AssertionId = 'A-LOAD-AGG';

    SELECT 'findings' AS ResultSet, * FROM #find;

    /*-- 11. DATA QUALITY ------------------------------------------------*/
    SELECT 'data_quality' AS ResultSet, Issue,
           CASE Issue
                   WHEN 'window'                               THEN 'ScopedInstances'
                   WHEN 'flow_metric_drift'                    THEN 'OverduePct'
                   WHEN 'engagement_is_not_quality'            THEN 'LoginBand'
                   WHEN 'users_without_quality_reading'        THEN 'OnTimePct'
                   WHEN 'unassigned_instances'                 THEN 'UnassignedInstances'
                   WHEN 'login_keyed_by_email'                 THEN 'LoginBand'
                   WHEN 'timing_measured_from_record_date'     THEN 'MedianDaysEarlyLate'
                   WHEN 'recording_lag'                        THEN 'MedianDaysEarlyLate'
                   WHEN 'implausible_completion_gaps'          THEN 'MedianDaysEarlyLate'
                   WHEN 'undocumented_role_id'                 THEN 'OtherRoleInstances'
                   WHEN 'instances_now_occurrences'             THEN 'Instances'
                   ELSE NULL END AS AppliesToMetric,
           Detail FROM (
        SELECT 'window' AS Issue,
               CONCAT(N'Scoped to obligations with a scheduled occurrence between ',
                      CONVERT(VARCHAR(10), @WindowStart, 23), N' and ', CONVERT(VARCHAR(10), @WindowEnd, 23),
                      N'. An obligation with no occurrence in this window is excluded entirely, not just its '
                    + N'overdue figures - it will not appear against any user here even if it exists '
                    + N'cumulatively.') AS Detail
        UNION ALL
        SELECT 'instances_now_occurrences' AS Issue,
               N'[ADDED 2026-10-01] Instances/PerformerInstances/ReviewerInstances/OtherRoleInstances/Overdue '
             + N'count every real scheduled OCCURRENCE in the window, not one per distinct obligation - an '
             + N'obligation recurring three times in the window counts as 3. ScopedInstances/'
             + N'AssignedInstancesDistinct/UnassignedInstances are the distinct-OBLIGATION counts; '
             + N'ScopedOccurrences/AssignedOccurrencesDistinct are the matching occurrence-grain totals. '
             + N'Do not divide one grain by the other.' AS Detail
        UNION ALL
        SELECT 'flow_metric_drift' AS Issue,
               N'Overdue is a live figure and moves between runs; stock metrics are stable.' AS Detail
        UNION ALL
        SELECT 'engagement_is_not_quality',
               N'Login frequency measures ENGAGEMENT and adoption, never compliance quality. On the '
             + N'reference tenant the never-login band showed the LOWEST overdue rate because those users '
             + N'are nominal reviewers on work active performers keep current. Every engagement assertion '
             + N'carries caveat confounded_by_role_mix and must be cited with it.'
        UNION ALL
        SELECT 'users_without_quality_reading',
               CONCAT(N'', COUNT(*), N' user(s) have no completed performer work in this scope, so they '
                    + N'have no on-time reading and are unclassified in the engagement/quality overlay '
                    + N'rather than assumed to be either.')
        FROM #rows WHERE OnTimePct IS NULL HAVING COUNT(*) > 0
        UNION ALL
        SELECT 'unassigned_instances',
               CONCAT(N'', @unassigned, N' obligation(s) in this scope have no assigned user at all and '
                    + N'therefore appear in no user row.')
        WHERE @unassigned > 0
        UNION ALL
        SELECT 'timing_measured_from_record_date',
               N'[v8] MedianDaysEarlyLate is the Close Date shown in RegTrack''s Detailed Report '
             + N'(ComplianceTransaction.StatusChangedOn of the newest transaction) minus the due date, '
             + N'for the person''s due dates as Performer that are Closed Timely or Closed Delayed. '
             + N'Negative = closed before the due date.'
        UNION ALL
        SELECT 'implausible_completion_gaps',
       CONCAT(N'', @timingOutliersExcluded, N' closed due date(s) show a gap of more than 365 days '
                    + N'between due date and close date - almost certainly bulk-migration or '
                    + N'backdated-schedule artifacts, not real behaviour. Excluded from every '
                    + N'MedianDaysEarlyLate figure in this report, customer-wide and per person.')
        WHERE @timingOutliersExcluded > 0
        UNION ALL
        SELECT 'login_keyed_by_email',
               N'UserLoginTrack is keyed by Email, not UserID. A user whose email changed, or who shares an '
             + N'address, may have an inaccurate login count. Engagement bands are indicative, not exact.'
        UNION ALL
        SELECT 'undocumented_role_id',
               N'[v8] OtherRoleInstances counts due dates where the person is in the Detailed Report''s '
             + N'Approver column and is not also the Performer or Reviewer of that due date.'
        WHERE EXISTS (SELECT 1 FROM #userOcc WHERE RoleKind = 'other')
    ) q;

    DROP TABLE #inst; DROP TABLE #occ; DROP TABLE #ovdocc; DROP TABLE #ovdInst;
    DROP TABLE #asg; DROP TABLE #occdr; DROP TABLE #asgPick; DROP TABLE #drUser; DROP TABLE #userOcc; DROP TABLE #quality;
    DROP TABLE #timing; DROP TABLE #medtiming;
    DROP TABLE #login; DROP TABLE #rowsOcc; DROP TABLE #rowsInst; DROP TABLE #rows; DROP TABLE #detector;
    DROP TABLE #assert; DROP TABLE #find;
END
GO
