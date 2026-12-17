/*===========================================================================
  RegTrack Insights - v2 (2026-12-17): Internal report, performer as in the Detailed Report
  Object : dbo.usp_Insights_Dimension_InternalOnly
  Base   : 14_usp_Insights_Dimension_InternalOnly_v1.sql

  Why    : v1 took the performer from the compliance's assignment today. RegTrack's Detailed Report
           takes it from each due date, so the performer split differed (1285/11425, 1 Oct - 17 Dec
           2026: 17 of 108 due dates). Every other number was already equal.
  Change : 1. Performer = InternalComplianceScheduledOn.Performerid when that is an active user of
              this customer, otherwise the assigned performer (Kendo_DetailedReport_Pagination).
           2. With more than one assigned performer, the last name in A-Z order is used, as there.
           3. RepeatOverdue shows the performer(s) of the overdue due dates, separated by a comma.
  Same   : which due dates are counted, the result sets, their columns and all other sections.
  Note   : due dates of one compliance can have different performers. It then counts once under each
           of them in Compliances and RepeatOverdueCompliances of the Owner rows. The due dates
           themselves still add up to the total.

  Errors : as v1.
  Rollback: re-run 14_usp_Insights_Dimension_InternalOnly_v1.sql
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER PROCEDURE dbo.usp_Insights_Dimension_InternalOnly
    @UserID      INT,
    @CustomerID  INT,
    @WindowStart DATETIME,
    @WindowEnd   DATETIME,
    @AsOf        DATETIME = NULL
AS
BEGIN
    -- [internal-only v2 2026-12-17]
    SET NOCOUNT ON;
    IF @AsOf IS NULL SET @AsOf = GETDATE();
    DECLARE @Today DATE = CAST(@AsOf AS DATE);
    DECLARE @RepeatCap INT = 50;

    /*-- 0. PRE-FLIGHT --------------------------------------------------*/
    IF @WindowStart IS NULL OR @WindowEnd IS NULL
        THROW 51112, N'INTERNAL DIMENSION - @WindowStart and @WindowEnd are required (resolve the period-picker choice to a concrete date range before calling).', 1;
    IF @WindowEnd <= @WindowStart
        THROW 51112, N'INTERNAL DIMENSION - @WindowEnd must be strictly after @WindowStart.', 1;

    /*  [TRAP] ComplianceCatagoryID is misspelled in the schema. */
    IF OBJECT_ID('tempdb..#access') IS NOT NULL DROP TABLE #access;
    SELECT DISTINCT ea.BranchID, ea.ComplianceCatagoryID AS CategoryID
    INTO #access
    FROM EntitiesAssignmentInternal ea
    JOIN CustomerBranch cb ON cb.ID = ea.BranchID
    WHERE ea.UserID = @UserID AND cb.CustomerID = @CustomerID AND cb.IsDeleted = 0 AND cb.Status = 1;

    DECLARE @hasAccess BIT = CASE WHEN EXISTS (SELECT 1 FROM #access) THEN 1 ELSE 0 END;

    /*  No internal access but some statutory access: a known user, told so (F-NOACCESS).
        Neither: refuse. */
    IF @hasAccess = 0 AND NOT EXISTS (SELECT 1 FROM dbo.tvfInsightsScopePairs(@UserID, @CustomerID))
        THROW 51110, N'SCOPE DENIED - user has no authorised location for this tenant. Refusing to compute.', 1;

    EXEC dbo.usp_Insights_AssertStatusCoverage;

    /*-- 1. THE DUE DATES -----------------------------------------------*/
    IF OBJECT_ID('tempdb..#inst') IS NOT NULL DROP TABLE #inst;
    SELECT ii.ID AS InstanceID, ii.CustomerBranchID AS BranchID, ic.IComplianceCategoryID AS CategoryID,
           -- 0 High, 1 Medium, 2 Low, 3 Critical (as the dashboard); 9 = not set
           CASE WHEN ic.IRiskType IN (0, 1, 2, 3) THEN CAST(ic.IRiskType AS INT) ELSE 9 END AS RiskType,
           CASE WHEN ic.IComplianceType = 1 THEN 1 ELSE 0 END AS IsChecklist,
           ISNULL(d.ID, 0) AS DepartmentID,
           p.PerformerID AS AssignedPerformerID,
           ic.ID AS ComplianceID
    INTO #inst
    FROM InternalComplianceInstance ii
    JOIN InternalCompliance ic ON ic.ID = ii.InternalComplianceID
    JOIN #access a ON a.BranchID = ii.CustomerBranchID AND a.CategoryID = ic.IComplianceCategoryID
    LEFT JOIN Department d ON d.ID = ii.DepartmentID
    CROSS APPLY (SELECT TOP 1 u.ID AS PerformerID
                 FROM InternalComplianceAssignment ica JOIN [User] u ON u.ID = ica.UserID
                 WHERE ica.InternalComplianceInstanceID = ii.ID AND ica.RoleID = 3
                   AND u.CustomerID = @CustomerID AND u.IsDeleted = 0 AND u.IsActive = 1
                 ORDER BY CONCAT(u.FirstName, ' ', u.LastName) DESC, u.ID) p
    WHERE ic.IsDeleted = 0 AND ic.IComplianceType IS NOT NULL AND p.PerformerID IS NOT NULL;
    CREATE CLUSTERED INDEX IX_inst ON #inst (InstanceID);

    IF OBJECT_ID('tempdb..#occ') IS NOT NULL DROP TABLE #occ;
    SELECT iso.ID AS ScheduledOnID, i.InstanceID, i.BranchID, i.CategoryID, i.RiskType, i.IsChecklist,
           i.DepartmentID,
           -- [v2] the performer saved on the due date, as the Detailed Report; else the assigned one
           ISNULL(sp.ID, i.AssignedPerformerID) AS PerformerID,
           CAST(iso.ScheduledOn AS DATE) AS DueDate,
           CASE
               WHEN sd.OverdueEligible = 1 AND CAST(iso.ScheduledOn AS DATE) < @Today THEN 'Overdue'
               WHEN sd.OverdueEligible = 1            THEN 'NotYetDue'
               WHEN lt.StatusId IN (2, 3, 11, 16, 18) THEN 'PendingForReview'
               WHEN lt.StatusId IN (6, 8)             THEN 'Rejected'
               WHEN lt.StatusId = 10                  THEN 'InProgress'
               WHEN lt.StatusId = 4                   THEN 'ClosedTimely'
               WHEN lt.StatusId = 5                   THEN 'ClosedDelayed'
               -- Approved is timed by its closing date, as RegTrack does
               WHEN lt.StatusId IN (7, 9) AND CAST(lt.StatusChangedOn AS DATE) <= CAST(iso.ScheduledOn AS DATE) THEN 'ClosedTimely'
               WHEN lt.StatusId IN (7, 9)             THEN 'ClosedDelayed'
               WHEN lt.StatusId = 15                  THEN 'NotApplicable'
               ELSE 'OtherStatus' END AS Bucket
    INTO #occ
    FROM #inst i
    JOIN InternalComplianceScheduledOn iso ON iso.InternalComplianceInstanceID = i.InstanceID
    CROSS APPLY (SELECT TOP 1 t.StatusId, t.StatusChangedOn
                 FROM InternalComplianceTransaction t
                 WHERE t.InternalComplianceScheduledOnID = iso.ID
                 ORDER BY t.Dated DESC, t.ID DESC) lt
    LEFT JOIN dbo.vInsightsStatusCurrent sd ON sd.StatusId = lt.StatusId
    LEFT JOIN [User] sp ON sp.ID = iso.Performerid AND sp.CustomerID = @CustomerID AND sp.IsDeleted = 0 AND sp.IsActive = 1
    WHERE iso.ScheduledOn >= @WindowStart AND iso.ScheduledOn < @WindowEnd
      AND iso.IsActive = 1 AND iso.IsUpcomingNotDeleted = 1
      -- RegTrack lists a due date only when its newest transaction has a known status
      AND EXISTS (SELECT 1 FROM InternalComplianceTransaction ct
                  JOIN ComplianceStatus cs ON cs.ID = ct.StatusId
                  WHERE ct.InternalComplianceScheduledOnID = iso.ID
                    AND ct.Dated = (SELECT MAX(m.Dated) FROM InternalComplianceTransaction m
                                    WHERE m.InternalComplianceScheduledOnID = iso.ID));
    CREATE UNIQUE CLUSTERED INDEX IX_occ ON #occ (ScheduledOnID);

    /*  Per compliance: how many of its due dates in the period have passed, and how many are still overdue. */
    IF OBJECT_ID('tempdb..#rep') IS NOT NULL DROP TABLE #rep;
    SELECT InstanceID,
           SUM(CASE WHEN DueDate < @Today   THEN 1 ELSE 0 END) AS PassedDueDates,
           SUM(CASE WHEN Bucket = 'Overdue' THEN 1 ELSE 0 END) AS OverdueDueDates
    INTO #rep
    FROM #occ GROUP BY InstanceID;
    CREATE CLUSTERED INDEX IX_rep ON #rep (InstanceID);

    /*-- 2. SECTIONS ----------------------------------------------------*/
    IF OBJECT_ID('tempdb..#keys') IS NOT NULL DROP TABLE #keys;
    SELECT o.ScheduledOnID, k.Section, k.Prefix, k.ItemID
    INTO #keys
    FROM #occ o
    JOIN #rep r ON r.InstanceID = o.InstanceID
    CROSS APPLY (VALUES
        ('ComplianceType', 'T', CAST(o.IsChecklist AS BIGINT)),
        ('Location',       'L', CAST(o.BranchID AS BIGINT)),
        ('Risk',           'R', CAST(o.RiskType AS BIGINT)),
        ('Category',       'C', CAST(o.CategoryID AS BIGINT)),
        ('Owner',          'O', CAST(o.PerformerID AS BIGINT)),
        ('Department',     'D', CAST(o.DepartmentID AS BIGINT)),
        ('DaysOverdue',    'A', CAST(CASE WHEN o.Bucket <> 'Overdue' THEN NULL
                                          WHEN DATEDIFF(DAY, o.DueDate, @Today) <= 30  THEN 1
                                          WHEN DATEDIFF(DAY, o.DueDate, @Today) <= 60  THEN 2
                                          WHEN DATEDIFF(DAY, o.DueDate, @Today) <= 90  THEN 3
                                          WHEN DATEDIFF(DAY, o.DueDate, @Today) <= 180 THEN 4
                                          ELSE 5 END AS BIGINT)),
        ('RepeatOverdue',  'I', CASE WHEN r.OverdueDueDates >= 2 THEN CAST(o.InstanceID AS BIGINT) END)
    ) k (Section, Prefix, ItemID)
    WHERE k.ItemID IS NOT NULL;

    IF OBJECT_ID('tempdb..#rows') IS NOT NULL DROP TABLE #rows;
    CREATE TABLE #rows (
        Section                  VARCHAR(20)   NOT NULL,
        Prefix                   CHAR(1)       NOT NULL,
        ItemID                   BIGINT        NOT NULL,
        SortOrder                INT           NOT NULL DEFAULT 0,
        ItemName                 NVARCHAR(400) NULL,
        LocationName             NVARCHAR(600) NULL,   -- RepeatOverdue: the location. Location: its entity.
        PerformerName            NVARCHAR(400) NULL,   -- RepeatOverdue only
        RiskLabel                VARCHAR(10)   NULL,   -- Risk and RepeatOverdue
        Compliances              INT NOT NULL,
        TotalDueDates            INT NOT NULL,
        Overdue                  INT NOT NULL,
        PendingForReview         INT NOT NULL,
        Rejected                 INT NOT NULL,
        InProgress               INT NOT NULL,
        NotYetDue                INT NOT NULL,
        ClosedTimely             INT NOT NULL,
        ClosedDelayed            INT NOT NULL,
        NotApplicable            INT NOT NULL,
        OtherStatus              INT NOT NULL,
        OverduePct               DECIMAL(5,1) NULL,
        OverdueOver90Days        INT NOT NULL,
        OldestDaysOverdue        INT NULL,
        RepeatOverdueCompliances INT NOT NULL,
        CriticalOverdue          INT NOT NULL,
        HighOverdue              INT NOT NULL,
        PRIMARY KEY (Section, ItemID)
    );

    INSERT #rows (Section, Prefix, ItemID, Compliances, TotalDueDates, Overdue, PendingForReview, Rejected, InProgress,
                  NotYetDue, ClosedTimely, ClosedDelayed, NotApplicable, OtherStatus, OverdueOver90Days,
                  OldestDaysOverdue, RepeatOverdueCompliances, CriticalOverdue, HighOverdue)
    SELECT k.Section, k.Prefix, k.ItemID,
           COUNT(DISTINCT o.InstanceID),
           COUNT(*),
           SUM(CASE WHEN o.Bucket = 'Overdue'          THEN 1 ELSE 0 END),
           SUM(CASE WHEN o.Bucket = 'PendingForReview' THEN 1 ELSE 0 END),
           SUM(CASE WHEN o.Bucket = 'Rejected'         THEN 1 ELSE 0 END),
           SUM(CASE WHEN o.Bucket = 'InProgress'       THEN 1 ELSE 0 END),
           SUM(CASE WHEN o.Bucket = 'NotYetDue'        THEN 1 ELSE 0 END),
           SUM(CASE WHEN o.Bucket = 'ClosedTimely'     THEN 1 ELSE 0 END),
           SUM(CASE WHEN o.Bucket = 'ClosedDelayed'    THEN 1 ELSE 0 END),
           SUM(CASE WHEN o.Bucket = 'NotApplicable'    THEN 1 ELSE 0 END),
           SUM(CASE WHEN o.Bucket = 'OtherStatus'      THEN 1 ELSE 0 END),
           SUM(CASE WHEN o.Bucket = 'Overdue' AND DATEDIFF(DAY, o.DueDate, @Today) > 90 THEN 1 ELSE 0 END),
           MAX(CASE WHEN o.Bucket = 'Overdue' THEN DATEDIFF(DAY, o.DueDate, @Today) END),
           COUNT(DISTINCT CASE WHEN r.OverdueDueDates >= 2 THEN o.InstanceID END),
           SUM(CASE WHEN o.Bucket = 'Overdue' AND o.RiskType = 3 THEN 1 ELSE 0 END),
           SUM(CASE WHEN o.Bucket = 'Overdue' AND o.RiskType = 0 THEN 1 ELSE 0 END)
    FROM #keys k
    JOIN #occ o ON o.ScheduledOnID = k.ScheduledOnID
    JOIN #rep r ON r.InstanceID = o.InstanceID
    GROUP BY k.Section, k.Prefix, k.ItemID;

    /*  Every risk level and every day group is listed, also when it is zero. */
    IF EXISTS (SELECT 1 FROM #occ)
        INSERT #rows (Section, Prefix, ItemID, Compliances, TotalDueDates, Overdue, PendingForReview, Rejected, InProgress,
                      NotYetDue, ClosedTimely, ClosedDelayed, NotApplicable, OtherStatus, OverdueOver90Days,
                      RepeatOverdueCompliances, CriticalOverdue, HighOverdue)
        SELECT v.Section, v.Prefix, v.ItemID, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0
        FROM (VALUES ('Risk','R',3), ('Risk','R',0), ('Risk','R',1), ('Risk','R',2),
                     ('DaysOverdue','A',1), ('DaysOverdue','A',2), ('DaysOverdue','A',3),
                     ('DaysOverdue','A',4), ('DaysOverdue','A',5)) v (Section, Prefix, ItemID)
        WHERE NOT EXISTS (SELECT 1 FROM #rows r WHERE r.Section = v.Section AND r.ItemID = v.ItemID);

    UPDATE #rows SET OverduePct = CASE WHEN TotalDueDates = 0 THEN NULL ELSE 100.0 * Overdue / TotalDueDates END;

    UPDATE #rows SET ItemName = CASE ItemID WHEN 1 THEN 'Internal Checklist' ELSE 'Internal' END
    WHERE Section = 'ComplianceType';

    UPDATE r SET ItemName = LEFT(cb.Name, 400), LocationName = LEFT(t.ApexName, 600)
    FROM #rows r
    JOIN CustomerBranch cb ON cb.ID = r.ItemID
    LEFT JOIN dbo.tvfInsightsEntityTree(@CustomerID) t ON t.BranchID = cb.ID
    WHERE r.Section = 'Location' AND cb.CustomerID = @CustomerID;

    UPDATE #rows SET
        RiskLabel = CASE ItemID WHEN 3 THEN 'Critical' WHEN 0 THEN 'High' WHEN 1 THEN 'Medium' WHEN 2 THEN 'Low' ELSE 'Not set' END,
        ItemName  = CASE ItemID WHEN 3 THEN 'Critical' WHEN 0 THEN 'High' WHEN 1 THEN 'Medium' WHEN 2 THEN 'Low' ELSE 'Not set' END,
        SortOrder = CASE ItemID WHEN 3 THEN 1 WHEN 0 THEN 2 WHEN 1 THEN 3 WHEN 2 THEN 4 ELSE 5 END
    WHERE Section = 'Risk';

    UPDATE #rows SET
        ItemName  = CASE ItemID WHEN 1 THEN '1-30 days' WHEN 2 THEN '31-60 days' WHEN 3 THEN '61-90 days'
                                WHEN 4 THEN '91-180 days' ELSE 'More than 180 days' END,
        SortOrder = ItemID
    WHERE Section = 'DaysOverdue';

    UPDATE r SET ItemName = LEFT(c.Name, 400)
    FROM #rows r JOIN InternalCompliancesCategory c ON c.ID = r.ItemID
    WHERE r.Section = 'Category';

    UPDATE r SET ItemName = LEFT(LTRIM(RTRIM(CONCAT(u.FirstName, ' ', u.LastName))), 400)
    FROM #rows r JOIN [User] u ON u.ID = r.ItemID
    WHERE r.Section = 'Owner' AND u.CustomerID = @CustomerID;

    UPDATE r SET ItemName = LEFT(d.Name, 400)
    FROM #rows r JOIN Department d ON d.ID = r.ItemID
    WHERE r.Section = 'Department' AND r.ItemID <> 0;
    UPDATE #rows SET ItemName = 'No department set' WHERE Section = 'Department' AND ItemID = 0;

    UPDATE r SET ItemName = LEFT(ic.IShortDescription, 400), LocationName = LEFT(cb.Name, 600),
                 PerformerName = LEFT(pn.Names, 400),
                 RiskLabel = CASE i.RiskType WHEN 3 THEN 'Critical' WHEN 0 THEN 'High' WHEN 1 THEN 'Medium' WHEN 2 THEN 'Low' ELSE 'Not set' END
    FROM #rows r
    JOIN #inst i ON i.InstanceID = r.ItemID
    JOIN InternalCompliance ic ON ic.ID = i.ComplianceID
    JOIN CustomerBranch cb ON cb.ID = i.BranchID
    CROSS APPLY (SELECT STRING_AGG(x.Name, N', ') WITHIN GROUP (ORDER BY x.Name) AS Names
                 FROM (SELECT DISTINCT CAST(LTRIM(RTRIM(CONCAT(u.FirstName, ' ', u.LastName))) AS NVARCHAR(MAX)) AS Name
                       FROM #occ o JOIN [User] u ON u.ID = o.PerformerID
                       WHERE o.InstanceID = i.InstanceID AND o.Bucket = 'Overdue') x) pn
    WHERE r.Section = 'RepeatOverdue';

    UPDATE #rows SET ItemName = 'Name not recorded' WHERE ItemName IS NULL OR LTRIM(RTRIM(ItemName)) = '';

    /*-- 3. RECONCILIATION ----------------------------------------------*/
    DECLARE @compliances INT, @total INT, @overdue INT, @pending INT, @rejected INT, @inProgress INT, @notYetDue INT,
            @timely INT, @delayed INT, @notApplicable INT, @other INT, @over90 INT, @oldest INT;
    SELECT @compliances   = COUNT(DISTINCT InstanceID),
           @total         = COUNT(*),
           @overdue       = ISNULL(SUM(CASE WHEN Bucket = 'Overdue'          THEN 1 ELSE 0 END), 0),
           @pending       = ISNULL(SUM(CASE WHEN Bucket = 'PendingForReview' THEN 1 ELSE 0 END), 0),
           @rejected      = ISNULL(SUM(CASE WHEN Bucket = 'Rejected'         THEN 1 ELSE 0 END), 0),
           @inProgress    = ISNULL(SUM(CASE WHEN Bucket = 'InProgress'       THEN 1 ELSE 0 END), 0),
           @notYetDue     = ISNULL(SUM(CASE WHEN Bucket = 'NotYetDue'        THEN 1 ELSE 0 END), 0),
           @timely        = ISNULL(SUM(CASE WHEN Bucket = 'ClosedTimely'     THEN 1 ELSE 0 END), 0),
           @delayed       = ISNULL(SUM(CASE WHEN Bucket = 'ClosedDelayed'    THEN 1 ELSE 0 END), 0),
           @notApplicable = ISNULL(SUM(CASE WHEN Bucket = 'NotApplicable'    THEN 1 ELSE 0 END), 0),
           @other         = ISNULL(SUM(CASE WHEN Bucket = 'OtherStatus'      THEN 1 ELSE 0 END), 0),
           @over90        = ISNULL(SUM(CASE WHEN Bucket = 'Overdue' AND DATEDIFF(DAY, DueDate, @Today) > 90 THEN 1 ELSE 0 END), 0),
           @oldest        = MAX(CASE WHEN Bucket = 'Overdue' THEN DATEDIFF(DAY, DueDate, @Today) END)
    FROM #occ;

    IF @total <> @overdue + @pending + @rejected + @inProgress + @notYetDue + @timely + @delayed + @notApplicable + @other
        THROW 51111, N'INTERNAL DIMENSION RECONCILIATION FAILED - the status groups do not add up to the total. Refusing to publish.', 1;

    IF @total > 0 AND EXISTS (
        SELECT 1
        FROM (VALUES ('ComplianceType'), ('Location'), ('Risk'), ('Category'), ('Owner'), ('Department')) s (Section)
        LEFT JOIN #rows r ON r.Section = s.Section
        GROUP BY s.Section
        HAVING ISNULL(SUM(r.TotalDueDates), 0) <> @total OR ISNULL(SUM(r.Overdue), 0) <> @overdue)
        THROW 51111, N'INTERNAL DIMENSION RECONCILIATION FAILED - a section does not add up to the total. Refusing to publish.', 1;

    IF (SELECT ISNULL(SUM(Overdue), 0) FROM #rows WHERE Section = 'DaysOverdue') <> @overdue
        THROW 51111, N'INTERNAL DIMENSION RECONCILIATION FAILED - the days-overdue groups do not add up to the overdue total. Refusing to publish.', 1;

    /*-- 4. TOTALS AND ROWS ---------------------------------------------*/
    DECLARE @overduePct DECIMAL(5,1) = CASE WHEN @total = 0 THEN NULL ELSE 100.0 * @overdue / @total END;
    DECLARE @repeatEligible INT = (SELECT COUNT(*) FROM #rep WHERE PassedDueDates  >= 2);
    DECLARE @repeat         INT = (SELECT COUNT(*) FROM #rep WHERE OverdueDueDates >= 2);
    DECLARE @never          INT = (SELECT COUNT(*) FROM #rep WHERE PassedDueDates  >= 2 AND OverdueDueDates = PassedDueDates);
    DECLARE @repeatDueDates INT = (SELECT ISNULL(SUM(OverdueDueDates), 0) FROM #rep WHERE OverdueDueDates >= 2);
    DECLARE @absent         BIT = CASE WHEN @hasAccess = 1 AND @total = 0 THEN 1 ELSE 0 END;

    SELECT
        'control_totals'  AS ResultSet,
        @hasAccess        AS HasInternalAccess,
        @absent           AS NothingDueInPeriod,
        CAST(1 AS BIT)    AS Reconciled,
        @compliances      AS Compliances,
        @total            AS TotalDueDates,
        @overdue          AS Overdue,
        @overduePct       AS OverduePct,
        @pending          AS PendingForReview,
        @rejected         AS Rejected,
        @inProgress       AS InProgress,
        @notYetDue        AS NotYetDue,
        @timely           AS ClosedTimely,
        @delayed          AS ClosedDelayed,
        @notApplicable    AS NotApplicable,
        @other            AS OtherStatus,
        @over90           AS OverdueOver90Days,
        @oldest           AS OldestDaysOverdue,
        @repeatEligible   AS CompliancesDueTwiceOrMore,
        @repeat           AS RepeatOverdueCompliances,
        @repeatDueDates   AS RepeatOverdueDueDates,
        @never            AS NeverDoneCompliances,
        CASE WHEN @repeat > @RepeatCap THEN @RepeatCap ELSE @repeat END                             AS RepeatOverdueListed,
        (SELECT COUNT(DISTINCT BranchID) FROM #access)                                              AS LocationsWithAccess,
        (SELECT COUNT(*) FROM #rows WHERE Section = 'Location')                                     AS LocationsWithDue,
        (SELECT COUNT(*) FROM #rows WHERE Section = 'Location' AND Overdue > 0)                     AS LocationsWithOverdue,
        (SELECT COUNT(*) FROM #rows WHERE Section = 'Owner')                                        AS Owners,
        (SELECT COUNT(*) FROM #rows WHERE Section = 'Owner' AND Overdue > 0)                        AS OwnersWithOverdue;

    /*  The repeat list is the only capped section; the totals above always hold the full count. */
    SELECT 'rows' AS ResultSet, x.Section, CONCAT(x.Prefix, '-', x.ItemID) AS RowKey, x.ItemName, x.LocationName,
           x.PerformerName, x.RiskLabel, x.Compliances, x.TotalDueDates, x.Overdue, x.PendingForReview, x.Rejected,
           x.InProgress, x.NotYetDue, x.ClosedTimely, x.ClosedDelayed, x.NotApplicable, x.OtherStatus, x.OverduePct,
           x.OverdueOver90Days, x.OldestDaysOverdue, x.RepeatOverdueCompliances, x.CriticalOverdue, x.HighOverdue
    FROM (SELECT r.*,
                 ROW_NUMBER() OVER (PARTITION BY r.Section ORDER BY r.SortOrder, r.Overdue DESC,
                     CASE r.RiskLabel WHEN 'Critical' THEN 1 WHEN 'High' THEN 2 WHEN 'Medium' THEN 3 WHEN 'Low' THEN 4 ELSE 5 END,
                     r.OldestDaysOverdue DESC, r.TotalDueDates DESC, r.ItemID) AS rn
          FROM #rows r) x
    WHERE x.Section <> 'RepeatOverdue' OR x.rn <= @RepeatCap
    ORDER BY x.Section, x.rn;

    /*-- 5. EMISSION POLICY ---------------------------------------------*/
    IF OBJECT_ID('tempdb..#detector') IS NOT NULL DROP TABLE #detector;
    CREATE TABLE #detector (
        Detector VARCHAR(40) PRIMARY KEY, Eligible INT, Flagged INT,
        FlaggedPct DECIMAL(5,1), EmitMode VARCHAR(12));

    /*  location_all_overdue: every due date there is overdue. At least 3, so one late item is not a pattern. */
    INSERT #detector (Detector, Eligible, Flagged)
    SELECT 'repeat_overdue', @repeatEligible, @repeat
    UNION ALL
    SELECT 'location_all_overdue',
           (SELECT COUNT(*) FROM #rows WHERE Section = 'Location' AND TotalDueDates >= 3),
           (SELECT COUNT(*) FROM #rows WHERE Section = 'Location' AND TotalDueDates >= 3 AND Overdue = TotalDueDates);

    UPDATE #detector SET FlaggedPct = CASE WHEN Eligible = 0 THEN 0 ELSE 100.0 * Flagged / Eligible END;
    UPDATE #detector
       SET EmitMode = CASE WHEN Flagged = 0        THEN 'none'
                           WHEN Eligible <= 5      THEN 'individual'
                           WHEN FlaggedPct > 20.0  THEN 'aggregate'
                           ELSE 'individual' END;

    IF EXISTS (SELECT 1 FROM #detector WHERE Flagged > Eligible)
        THROW 51040, N'DETECTOR CONTRACT VIOLATED - a detector flagged more rows than it declared eligible. Flagged and Eligible must come from the same population. Refusing to emit.', 1;

    SELECT 'detector_policy' AS ResultSet, * FROM #detector;

    /*-- 6. ASSERTIONS ---------------------------------------------------*/
    IF OBJECT_ID('tempdb..#assert') IS NOT NULL DROP TABLE #assert;
    CREATE TABLE #assert (
        AssertionId VARCHAR(20), Metric VARCHAR(60), ScopeLabel NVARCHAR(500),
        Value DECIMAL(18,2), Rank_ INT NULL, OfN INT NULL,
        ComparatorValue DECIMAL(18,2) NULL, VsComparatorPP DECIMAL(9,2) NULL,
        Direction VARCHAR(10) NULL, Caveat NVARCHAR(500) NULL);

    IF @hasAccess = 0
        INSERT #assert VALUES ('A-NOACCESS','internal_due_dates',N'tenant',0,NULL,NULL,NULL,NULL,NULL,
            N'the user has no access to internal compliances in RegTrack - zero says nothing about the company');
    IF @absent = 1
        INSERT #assert VALUES ('A-ABSENT','internal_due_dates',N'tenant',0,NULL,NULL,NULL,NULL,NULL,
            N'the user has internal access, but no internal compliance is due in this period');

    IF @total > 0
    BEGIN
        INSERT #assert VALUES
            ('A-OVERDUE','overdue_count',N'all internal compliances',@overdue,NULL,@total,NULL,NULL,NULL,N'counts due dates, not distinct compliances'),
            ('A-OVERDUE-PCT','overdue_pct',N'all internal compliances',@overduePct,NULL,@total,NULL,NULL,NULL,N'overdue divided by total due dates');

        INSERT #assert
        SELECT CASE ItemID WHEN 3 THEN 'A-CRIT' ELSE 'A-HIGH' END, 'overdue_count', ItemName, Overdue, NULL, TotalDueDates,
               NULL, NULL, NULL, N'counts due dates of this risk level'
        FROM #rows WHERE Section = 'Risk' AND ItemID IN (3, 0) AND Overdue > 0;

        IF @over90 > 0
            INSERT #assert VALUES ('A-OVER90','overdue_over_90_days',N'overdue internal compliances',@over90,NULL,@overdue,NULL,NULL,NULL,
                N'days counted from the due date to the report date; a share of the overdue ones, not of all');

        IF @repeat > 0
            INSERT #assert VALUES ('A-REPEAT','repeat_overdue_compliances',N'internal compliances due two or more times',@repeat,NULL,@repeatEligible,NULL,NULL,NULL,
                N'counts distinct compliances with two or more overdue due dates in this period');
        IF @never > 0
            INSERT #assert VALUES ('A-NEVER','never_done_compliances',N'internal compliances due two or more times',@never,NULL,@repeatEligible,NULL,NULL,NULL,
                N'counts distinct compliances where every due date that has passed in this period is still overdue');

        INSERT #assert
        SELECT TOP 1 'A-LOC-TOP','overdue_count',ItemName,Overdue,1,TotalDueDates,NULL,NULL,NULL,N'location with the most overdue internal compliances'
        FROM #rows WHERE Section = 'Location' AND Overdue > 0 ORDER BY Overdue DESC, TotalDueDates DESC, ItemID;

        IF (SELECT EmitMode FROM #detector WHERE Detector = 'location_all_overdue') = 'individual'
            INSERT #assert
            SELECT TOP 5 'A-LOC-ALL-' + CAST(ROW_NUMBER() OVER (ORDER BY TotalDueDates DESC, ItemID) AS VARCHAR(5)),
                   'overdue_count', ItemName, Overdue, NULL, TotalDueDates, NULL, NULL, NULL, N'every internal compliance due here is overdue'
            FROM #rows WHERE Section = 'Location' AND TotalDueDates >= 3 AND Overdue = TotalDueDates
            ORDER BY TotalDueDates DESC, ItemID;
        ELSE IF (SELECT EmitMode FROM #detector WHERE Detector = 'location_all_overdue') = 'aggregate'
            INSERT #assert
            SELECT 'A-LOC-ALL-AGG','locations_all_overdue',N'locations with 3 or more due dates',Flagged,NULL,Eligible,NULL,NULL,NULL,
                   N'locations where every internal compliance due is overdue'
            FROM #detector WHERE Detector = 'location_all_overdue';

        INSERT #assert
        SELECT TOP 1 'A-CAT-TOP','overdue_count',ItemName,Overdue,1,TotalDueDates,NULL,NULL,NULL,N'internal category with the most overdue'
        FROM #rows WHERE Section = 'Category' AND Overdue > 0 ORDER BY Overdue DESC, TotalDueDates DESC, ItemID;

        INSERT #assert
        SELECT TOP 1 'A-OWNER-TOP','overdue_count',ItemName,Overdue,1,TotalDueDates,NULL,NULL,NULL,N'performer with the most overdue internal compliances'
        FROM #rows WHERE Section = 'Owner' AND Overdue > 0 ORDER BY Overdue DESC, TotalDueDates DESC, ItemID;

        INSERT #assert
        SELECT 'A-NODEPT','due_dates_without_department',N'all internal compliances',TotalDueDates,NULL,@total,NULL,NULL,NULL,N'no department is set on the compliance in RegTrack'
        FROM #rows WHERE Section = 'Department' AND ItemID = 0;
    END;

    SELECT 'assertions' AS ResultSet, * FROM #assert;

    /*-- 7. FINDINGS -----------------------------------------------------*/
    IF OBJECT_ID('tempdb..#find') IS NOT NULL DROP TABLE #find;
    CREATE TABLE #find (FindingId VARCHAR(20), Severity VARCHAR(10),
        Headline NVARCHAR(1000), AssertionIds VARCHAR(400), NarrativeGuard NVARCHAR(500) NULL);

    INSERT #find
    SELECT 'F-NOACCESS','medium', N'You do not have access to internal compliances in RegTrack', 'A-NOACCESS',
           N'Never say the company has no internal compliances. This user simply cannot see them.'
    WHERE @hasAccess = 0;

    INSERT #find
    SELECT 'F-ABSENT','medium', N'No internal compliances are due in this period', 'A-ABSENT',
           N'State it as a plain fact. Some may be due in another period.'
    WHERE @absent = 1;

    INSERT #find
    SELECT 'F-OVERDUE','high',
           CONCAT(CAST(Value AS INT), N' of ', OfN, N' internal compliances due in this period are overdue (', @overduePct, N'%)'),
           'A-OVERDUE,A-OVERDUE-PCT', N'Internal compliances are the company''s own rules. Never call them a breach of law.'
    FROM #assert WHERE AssertionId = 'A-OVERDUE' AND Value > 0;

    INSERT #find
    SELECT 'F-CRIT','high',
           CONCAT(CAST(Value AS INT), N' of ', OfN, N' Critical internal compliances are overdue'),
           'A-CRIT', NULL
    FROM #assert WHERE AssertionId = 'A-CRIT';

    INSERT #find
    SELECT 'F-REPEAT','high',
           CONCAT(CAST(Value AS INT), N' of ', OfN, N' internal compliances that were due two or more times are overdue two or more times'),
           CASE WHEN @never > 0 THEN 'A-REPEAT,A-NEVER' ELSE 'A-REPEAT' END,
           N'These are distinct compliances, not due dates. Say what the pattern is, never why it happens.'
    FROM #assert WHERE AssertionId = 'A-REPEAT';

    INSERT #find
    SELECT 'F-OVER90','medium',
           CONCAT(CAST(Value AS INT), N' of ', OfN, N' overdue internal compliances are more than 90 days late'),
           'A-OVER90', N'Days run to the report date, so this grows until the work is closed.'
    FROM #assert WHERE AssertionId = 'A-OVER90';

    INSERT #find
    SELECT 'F-LOC','medium',
           CONCAT(ScopeLabel, N' has the most overdue internal compliances: ', CAST(Value AS INT), N' of ', OfN),
           AssertionId, NULL
    FROM #assert WHERE AssertionId = 'A-LOC-TOP';

    INSERT #find
    SELECT 'F-LOC-ALL','medium',
           CASE WHEN AssertionId = 'A-LOC-ALL-AGG'
                THEN CONCAT(N'At ', CAST(Value AS INT), N' of ', OfN, N' locations with 3 or more internal compliances due, every one is overdue')
                ELSE CONCAT(N'All ', OfN, N' internal compliances due at ', ScopeLabel, N' are overdue') END,
           AssertionId, NULL
    FROM #assert WHERE AssertionId LIKE 'A-LOC-ALL-%';

    INSERT #find
    SELECT 'F-OWNER','medium',
           CONCAT(ScopeLabel, N' holds the most overdue internal compliances: ', CAST(Value AS INT), N' of ', OfN),
           AssertionId, N'This is about workload and follow-up. Never judge the person or say why the work is late.'
    FROM #assert WHERE AssertionId = 'A-OWNER-TOP';

    INSERT #find
    SELECT 'F-NODEPT','medium',
           CONCAT(CAST(Value AS INT), N' of ', OfN, N' internal compliances due have no department set'),
           AssertionId, N'They all have a performer. Only the department is missing in RegTrack.'
    FROM #assert WHERE AssertionId = 'A-NODEPT';

    SELECT 'findings' AS ResultSet, * FROM #find;

    /*-- 8. DATA QUALITY -------------------------------------------------*/
    SELECT 'data_quality' AS ResultSet, Issue, AppliesToMetric, Detail FROM (
        SELECT 'window' AS Issue, 'TotalDueDates' AS AppliesToMetric,
               CONCAT(N'Counts every active due date between ',
                      CONVERT(VARCHAR(10), @WindowStart, 23), N' and ', CONVERT(VARCHAR(10), @WindowEnd, 23),
                      N' (one row per due date, as in RegTrack''s Detailed Report). A compliance due three times counts three times.') AS Detail
        UNION ALL
        SELECT 'compliance_types', 'TotalDueDates',
               N'Internal here means Internal and Internal Checklist together. The RegTrack dashboard can leave Internal Checklist out, so its total can be lower.'
        UNION ALL
        SELECT 'internal_access', 'TotalDueDates',
               CASE WHEN @hasAccess = 1
                    THEN N'Only the locations and internal categories you have access to in RegTrack are counted, as in the Detailed Report.'
                    ELSE N'You do not have access to internal compliances in RegTrack. Figures are zero for that reason only; the company may have internal compliances.' END
        UNION ALL
        SELECT 'flow_metric_drift', 'Overdue',
               N'Overdue means the due date has passed and the status is still Open. It changes as work is closed.'
        UNION ALL
        SELECT 'other_status', 'OtherStatus',
               CONCAT(@other, N' due date(s) carry a status outside the usual groups, such as an interim review or a deviation. They are in the total, not in Overdue.')
        WHERE @other > 0
        UNION ALL
        SELECT 'repeat_list_capped', 'RepeatOverdueCompliances',
               CONCAT(N'The list shows the first ', @RepeatCap, N' of ', @repeat, N' compliances that are overdue two or more times, most overdue first.')
        WHERE @repeat > @RepeatCap
    ) q;

    DROP TABLE #access; DROP TABLE #inst; DROP TABLE #occ; DROP TABLE #rep; DROP TABLE #keys;
    DROP TABLE #rows; DROP TABLE #detector; DROP TABLE #assert; DROP TABLE #find;
END
GO
IF CHARINDEX('[internal-only v2 2026-12-17]', OBJECT_DEFINITION(OBJECT_ID('dbo.usp_Insights_Dimension_InternalOnly'))) > 0
    PRINT 'OK - usp_Insights_Dimension_InternalOnly is installed in ' + DB_NAME() + '.';
ELSE
    RAISERROR('NOT INSTALLED - usp_Insights_Dimension_InternalOnly. Check the database (vitComplianceSystem) and that this login may create it.', 16, 1);
GO
