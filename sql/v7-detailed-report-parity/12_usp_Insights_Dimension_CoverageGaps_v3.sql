/*===========================================================================
  RegTrack Insights - v3 (2026-12-16): all four types, no false "0 gaps"
  Object : dbo.usp_Insights_Dimension_CoverageGaps
  Base   : sql/v2/47 (what UAT runs)
  Needs  : 05_tvfInsightsScopedInstancesAllTypes_v1.sql, installed FIRST

  Change : 1. Counts all four statutory types. Internal stays out.
           2. No group with enough similar locations = nothing was compared. The
              page is told so; 0 gaps no longer reads as an all-clear.
           3. A location where the user has no Labour access is flagged
              no_labour_access, not no_labour_obligations.
           4. Every location shows its real Labour count. Non-comparable ones (head
              office and similar) always showed 0.
           5. "Not set up at N locations" counts locations; it counted pairs.
           6. Declares where the 95% rule cannot flag a single missing item
              (groups of fewer than 20). The rules themselves are unchanged.

  Detailed Report: no equivalent. This compares which Labour compliances are SET
  UP per location; the Detailed Report lists due dates.

  Error block: unchanged (51200, 51201, 51202, 51205, 51040).
  Rollback   : re-run sql/v2/47_usp_Insights_Dimension_CoverageGaps_v2.sql
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER PROCEDURE dbo.usp_Insights_Dimension_CoverageGaps
    @UserID          INT,
    @CustomerID      INT,
    @AsOf            DATETIME     = NULL,
    @CoverageThreshold DECIMAL(5,4) = 0.95,   -- peers carrying it, as a share
    @MinPeers        INT          = 10,       -- smallest peer set worth comparing
    @LabourCategory  INT          = 2
AS
BEGIN
    SET NOCOUNT ON;
    IF @AsOf IS NULL SET @AsOf = GETDATE();

    /*-- 0. PRE-FLIGHT - fail closed ---------------------------------------*/
    IF NOT EXISTS (SELECT 1 FROM dbo.tvfInsightsScopePairs(@UserID, @CustomerID))
        THROW 51200, N'SCOPE DENIED - user has no authorised (branch, category) pairs for this tenant. Refusing to compute.', 1;

    EXEC dbo.usp_Insights_AssertStatusCoverage;

    /*  Establishment class comes from the DICTIONARY, never a literal, so the
        BA can move Warehouse into retail (or out) without touching code.     */
    IF OBJECT_ID('tempdb..#class') IS NOT NULL DROP TABLE #class;
    SELECT TRY_CAST(p.RawValue AS INT) AS NodeTypeId, p.Meaning AS Class
    INTO #class
    FROM dbo.InsightsEnumPolarity p
    JOIN dbo.InsightsDictionaryVersion v ON v.VersionId = p.VersionId AND v.IsCurrent = 1
    WHERE p.Semantic = 'CustomerBranch.Type' AND TRY_CAST(p.RawValue AS INT) IS NOT NULL;

    IF NOT EXISTS (SELECT 1 FROM #class)
        THROW 51205, N'DICTIONARY GAP - no CustomerBranch.Type values are classified in InsightsEnumPolarity. Seed the NodeType classification (retail / warehouse / plant / office / nonphysical) and re-run.', 1;

    /*-- 1. THE PEER POPULATION ------------------------------------------
        Leaf, operating, in scope, with a known class. Unknown NodeType values
        (17 exist in production, none in NodeType) are classed 'unknown' and
        excluded - never compared, always declared.                          */
    IF OBJECT_ID('tempdb..#branch') IS NOT NULL DROP TABLE #branch;
    CREATE TABLE #branch (
        BranchID    INT           NOT NULL PRIMARY KEY,
        BranchName  NVARCHAR(600) NULL,
        StateID     INT           NULL,
        NodeTypeId  INT           NULL,
        Class       VARCHAR(20)   NOT NULL,
        Comparable  BIT           NOT NULL,   -- retail | warehouse | plant only
        HasLabourAccess BIT       NOT NULL DEFAULT 0   -- [v3] may this user see Labour here at all
    );
    INSERT #branch (BranchID, BranchName, StateID, NodeTypeId, Class, Comparable)
    SELECT DISTINCT cb.ID, cb.Name, cb.StateID, cb.Type,
           ISNULL(c.Class, 'unknown'),
           CASE WHEN ISNULL(c.Class,'unknown') IN ('retail','warehouse','plant') THEN 1 ELSE 0 END
    FROM CustomerBranch cb
    JOIN dbo.tvfInsightsScopePairs(@UserID, @CustomerID) sp ON sp.BranchID = cb.ID
    LEFT JOIN #class c ON c.NodeTypeId = cb.Type
    WHERE cb.CustomerID = @CustomerID AND cb.IsDeleted = 0 AND cb.Status = 1
      AND NOT EXISTS (SELECT 1 FROM CustomerBranch ch
                      WHERE ch.ParentID = cb.ID AND ch.IsDeleted = 0 AND ch.Status = 1);

    /*  [v3 2026-12-16] RegTrack gives access per location AND category. Without Labour access the
        count is 0 because it is hidden, which must not read as "nothing is set up here". */
    UPDATE b SET HasLabourAccess = 1
    FROM #branch b
    WHERE EXISTS (SELECT 1 FROM dbo.tvfInsightsScopePairs(@UserID, @CustomerID) sp
                  WHERE sp.BranchID = b.BranchID AND sp.CategoryId = @LabourCategory);

    /*-- 2. LABOUR OBLIGATIONS PER BRANCH, and the S&E / threshold tags ------
        [TRAP] Threshold-bearing obligations are identified by ACT NAME pattern
        because no applicability-rules table exists. This is a declared
        approximation, not a precise filter. Extend the patterns as BAs rule.  */
    IF OBJECT_ID('tempdb..#obl') IS NOT NULL DROP TABLE #obl;
    CREATE TABLE #obl (
        BranchID     INT NOT NULL,
        ComplianceID INT NOT NULL,
        ActID        INT NULL,
        ActName      NVARCHAR(500) NULL,
        IsShopsAct   BIT NOT NULL,      -- S&E-derived -> reduced confidence
        IsThresholdObligation BIT NOT NULL,   -- excluded from comparison
        PRIMARY KEY (BranchID, ComplianceID)
    );
    /*  [v2 2026-10-27] The shared estate (tvfInsightsScopedInstancesAllTypes: scope pairs,
        compliance and Act not deleted, visible, all four statutory types, active performer),
        materialised first, then narrowed to Labour at the leaf branches. */
    IF OBJECT_ID('tempdb..#scoped') IS NOT NULL DROP TABLE #scoped;
    SELECT s.BranchID, s.ComplianceID, s.ActID, s.CategoryId
    INTO #scoped
    FROM dbo.tvfInsightsScopedInstancesAllTypes(@UserID, @CustomerID) s
    WHERE s.CategoryId = @LabourCategory;
    CREATE CLUSTERED INDEX IX_scoped ON #scoped (BranchID, ComplianceID);

    INSERT #obl (BranchID, ComplianceID, ActID, ActName, IsShopsAct, IsThresholdObligation)
    SELECT DISTINCT b.BranchID, s.ComplianceID, a.ID, a.Name,
        CASE WHEN a.Name LIKE '%Shops%' OR a.Name LIKE '%Dookan%' OR a.Name LIKE '%Commercial Establishment%'
             THEN 1 ELSE 0 END,
        CASE WHEN c.ShortDescription LIKE '%creche%'  OR c.ShortDescription LIKE '%cr' + NCHAR(232) + 'che%'
               OR c.ShortDescription LIKE '%canteen%'
               OR c.ShortDescription LIKE '%welfare officer%'
               OR a.Name LIKE '%Contract Labour%'
             THEN 1 ELSE 0 END
    FROM #branch b
    JOIN #scoped s    ON s.BranchID = b.BranchID
    JOIN Compliance c ON c.ID = s.ComplianceID
    JOIN Act a        ON a.ID = s.ActID;

    /*  Peer set = comparable branches that carry at least one Labour obligation. */
    IF OBJECT_ID('tempdb..#peer') IS NOT NULL DROP TABLE #peer;
    SELECT b.BranchID, b.BranchName, b.StateID, b.Class
    INTO #peer
    FROM #branch b
    WHERE b.Comparable = 1 AND b.StateID IS NOT NULL
      AND EXISTS (SELECT 1 FROM #obl o WHERE o.BranchID = b.BranchID);

    IF OBJECT_ID('tempdb..#group') IS NOT NULL DROP TABLE #group;
    SELECT StateID, Class, COUNT(*) AS Peers
    INTO #group
    FROM #peer GROUP BY StateID, Class;

    /*-- 3. NEAR-UNIVERSAL OBLIGATIONS per (state, class) ------------------*/
    IF OBJECT_ID('tempdb..#nu') IS NOT NULL DROP TABLE #nu;
    SELECT o.ComplianceID, p.StateID, p.Class,
           MAX(o.ActName) AS ActName,
           MAX(CAST(o.IsShopsAct AS INT)) AS IsShopsAct,
           COUNT(DISTINCT p.BranchID) AS PeersHaving,
           g.Peers,
           CAST(1.0 * COUNT(DISTINCT p.BranchID) / g.Peers AS DECIMAL(5,4)) AS Coverage
    INTO #nu
    FROM #peer p
    JOIN #obl o ON o.BranchID = p.BranchID AND o.IsThresholdObligation = 0
    JOIN #group g ON g.StateID = p.StateID AND g.Class = p.Class
    WHERE g.Peers >= @MinPeers
    GROUP BY o.ComplianceID, p.StateID, p.Class, g.Peers
    HAVING 1.0 * COUNT(DISTINCT p.BranchID) / g.Peers >= @CoverageThreshold
       AND COUNT(DISTINCT p.BranchID) < g.Peers;     -- someone is missing it

    /*-- 4. THE GAPS: (peer, near-universal obligation it lacks) -----------*/
    IF OBJECT_ID('tempdb..#gap') IS NOT NULL DROP TABLE #gap;
    SELECT p.BranchID, p.BranchName, p.StateID, p.Class,
           nu.ComplianceID, nu.ActName, nu.IsShopsAct, nu.PeersHaving, nu.Peers, nu.Coverage,
           CASE WHEN nu.IsShopsAct = 1 THEN 'reduced' ELSE 'full' END AS Confidence
    INTO #gap
    FROM #nu nu
    JOIN #peer p ON p.StateID = nu.StateID AND p.Class = nu.Class
    WHERE NOT EXISTS (SELECT 1 FROM #obl o
                      WHERE o.BranchID = p.BranchID AND o.ComplianceID = nu.ComplianceID);

    /*-- 5. UNDER-CONFIGURED: materially below the peer-set MEDIAN ---------
        Peer-relative (CLAUDE.md Sec.4): below 60% of the (state, class) median
        distinct-Labour-obligation count. An absolute floor would flag every
        small-format store on every tenant.                                   */
    IF OBJECT_ID('tempdb..#load') IS NOT NULL DROP TABLE #load;
    /*  [v3 2026-12-16] Every location gets its real count; the median still uses peers only.
        Counting peers only made head offices and other non-comparable locations show 0. */
    SELECT b.BranchID, b.StateID, b.Class, COUNT(DISTINCT o.ComplianceID) AS LabourCount
    INTO #load
    FROM #branch b JOIN #obl o ON o.BranchID = b.BranchID
    GROUP BY b.BranchID, b.StateID, b.Class;

    IF OBJECT_ID('tempdb..#median') IS NOT NULL DROP TABLE #median;
    SELECT DISTINCT StateID, Class,
           PERCENTILE_CONT(0.5) WITHIN GROUP (ORDER BY LabourCount)
               OVER (PARTITION BY StateID, Class) AS MedianCount
    INTO #median FROM #load
    WHERE BranchID IN (SELECT BranchID FROM #peer);

    /*-- 6. PER-BRANCH ROWS - from the BRANCH list, not the gap set ---------*/
    IF OBJECT_ID('tempdb..#rows') IS NOT NULL DROP TABLE #rows;
    CREATE TABLE #rows (
        BranchID              INT           NOT NULL PRIMARY KEY,
        BranchName            NVARCHAR(600) NULL,
        StateID               INT           NULL,
        NodeTypeId            INT           NULL,
        Class                 VARCHAR(20)   NOT NULL,
        InPeerSet             BIT           NOT NULL,
        PeerSetSize           INT           NULL,
        LabourObligations     INT           NOT NULL,
        PeerMedianObligations DECIMAL(9,1)  NULL,
        PctOfPeerMedian       DECIMAL(6,1)  NULL,
        Gaps                  INT           NOT NULL,
        GapsFullConfidence    INT           NOT NULL,
        GapsReducedConfidence INT           NOT NULL,
        UnderConfigured       BIT           NOT NULL,
        GapRank               INT           NULL,
        Flags                 VARCHAR(200)  NULL
    );
    INSERT #rows (BranchID, BranchName, StateID, NodeTypeId, Class, InPeerSet, PeerSetSize,
                  LabourObligations, PeerMedianObligations, PctOfPeerMedian,
                  Gaps, GapsFullConfidence, GapsReducedConfidence, UnderConfigured)
    SELECT b.BranchID, b.BranchName, b.StateID, b.NodeTypeId, b.Class,
           CASE WHEN p.BranchID IS NOT NULL THEN 1 ELSE 0 END,
           g.Peers,
           ISNULL(l.LabourCount, 0),
           m.MedianCount,
           CASE WHEN m.MedianCount > 0 THEN 100.0 * ISNULL(l.LabourCount,0) / m.MedianCount END,
           ISNULL(gp.n, 0), ISNULL(gp.nfull, 0), ISNULL(gp.nred, 0),
           CASE WHEN p.BranchID IS NOT NULL AND g.Peers >= @MinPeers
                 AND m.MedianCount > 0 AND ISNULL(l.LabourCount,0) < 0.60 * m.MedianCount
                THEN 1 ELSE 0 END
    FROM #branch b
    LEFT JOIN #peer   p  ON p.BranchID = b.BranchID
    LEFT JOIN #group  g  ON g.StateID = b.StateID AND g.Class = b.Class
    LEFT JOIN #load   l  ON l.BranchID = b.BranchID
    LEFT JOIN #median m  ON m.StateID = b.StateID AND m.Class = b.Class
    LEFT JOIN (SELECT BranchID, COUNT(*) AS n,
                      SUM(CASE WHEN Confidence='full' THEN 1 ELSE 0 END) AS nfull,
                      SUM(CASE WHEN Confidence='reduced' THEN 1 ELSE 0 END) AS nred
               FROM #gap GROUP BY BranchID) gp ON gp.BranchID = b.BranchID;

    ;WITH rk AS (SELECT BranchID, RANK() OVER (ORDER BY Gaps DESC) AS n FROM #rows WHERE Gaps > 0)
    UPDATE #rows SET GapRank = rk.n FROM #rows JOIN rk ON rk.BranchID = #rows.BranchID;

    UPDATE r SET Flags = STUFF(
          CASE WHEN r.Class = 'unknown'                                  THEN ',unknown_node_type'     ELSE '' END
        + CASE WHEN r.Class IN ('office','nonphysical')                  THEN ',not_comparable_class'  ELSE '' END
        + CASE WHEN r.InPeerSet = 1 AND ISNULL(r.PeerSetSize,0) < @MinPeers THEN ',peer_set_too_small' ELSE '' END
        + CASE WHEN r.Gaps > 0                                           THEN ',coverage_gap'          ELSE '' END
        + CASE WHEN r.UnderConfigured = 1                                THEN ',under_configured'      ELSE '' END
        + CASE WHEN b.HasLabourAccess = 0                                THEN ',no_labour_access'      ELSE '' END
        + CASE WHEN r.LabourObligations = 0 AND b.Comparable = 1 AND b.HasLabourAccess = 1
                                                                         THEN ',no_labour_obligations' ELSE '' END
        , 1, 1, '')
    FROM #rows r JOIN #branch b ON b.BranchID = r.BranchID;

    /*-- 7. CONTROL TOTALS + RECONCILIATION -------------------------------*/
    DECLARE @gapTotal INT = (SELECT COUNT(*) FROM #gap);
    DECLARE @gapRows  INT = (SELECT ISNULL(SUM(Gaps),0) FROM #rows);
    IF @gapTotal <> @gapRows
        THROW 51201, N'COVERAGE GAPS RECONCILIATION FAILED - per-branch gap counts do not tie to the gap set. Refusing to publish.', 1;

    DECLARE @qualifying INT = (SELECT COUNT(*) FROM #group WHERE Peers >= @MinPeers);
    DECLARE @branchTotal INT = (SELECT COUNT(*) FROM #branch);
    DECLARE @rowTotal    INT = (SELECT COUNT(*) FROM #rows);
    IF @branchTotal <> @rowTotal
        THROW 51202, N'COVERAGE GAPS RECONCILIATION FAILED - rows do not cover every in-scope leaf branch.', 1;

    SELECT 'control_totals' AS ResultSet,
        @branchTotal                                              AS LeafBranchesInScope,
        (SELECT COUNT(*) FROM #peer)                              AS PeerSetBranches,
        (SELECT COUNT(*) FROM #group WHERE Peers >= @MinPeers)    AS PeerGroupsQualifying,
        (SELECT COUNT(*) FROM #group WHERE Peers <  @MinPeers)    AS PeerGroupsTooSmall,
        (SELECT COUNT(*) FROM #nu)                                AS NearUniversalObligations,
        @gapTotal                                                 AS Gaps,
        @gapRows                                                  AS SumOfRowGaps,
        CAST(1 AS BIT)                                            AS Reconciled,
        (SELECT COUNT(*) FROM #gap WHERE Confidence='full')       AS GapsFullConfidence,
        (SELECT COUNT(*) FROM #gap WHERE Confidence='reduced')    AS GapsReducedConfidence,
        (SELECT COUNT(DISTINCT BranchID) FROM #gap)               AS BranchesWithGaps,
        (SELECT COUNT(*) FROM #rows WHERE UnderConfigured = 1)    AS UnderConfiguredBranches,
        (SELECT COUNT(*) FROM #branch WHERE Class = 'unknown')    AS UnknownNodeType,
        (SELECT COUNT(DISTINCT ComplianceID) FROM #obl WHERE IsThresholdObligation = 1) AS ThresholdObligationsExcluded,
        @CoverageThreshold                                        AS CoverageThreshold,
        @MinPeers                                                 AS MinPeers,
        N'Peer key = state x establishment class (CustomerBranch.Type via NodeType). Labour = Act.ComplianceCategoryId. REVIEW CANDIDATES, not violations.' AS Method;

    /*-- 8. ROWS ------------------------------------------------------------*/
    SELECT 'rows' AS ResultSet, * FROM #rows ORDER BY Gaps DESC, LabourObligations DESC;

    /*-- 9. DETECTOR POLICY (CLAUDE.md Sec.4) ------------------------------*/
    IF OBJECT_ID('tempdb..#detector') IS NOT NULL DROP TABLE #detector;
    CREATE TABLE #detector (Detector VARCHAR(40) PRIMARY KEY, Eligible INT, Flagged INT,
                            FlaggedPct DECIMAL(5,1), EmitMode VARCHAR(12));
    DECLARE @eligible INT = (SELECT COUNT(*) FROM #rows WHERE InPeerSet = 1);
    INSERT #detector (Detector, Eligible, Flagged)
    SELECT 'coverage_gap',     @eligible, (SELECT COUNT(*) FROM #rows WHERE Gaps > 0)
    UNION ALL SELECT 'under_configured', @eligible, (SELECT COUNT(*) FROM #rows WHERE UnderConfigured = 1);
    UPDATE #detector SET FlaggedPct = CASE WHEN Eligible=0 THEN 0 ELSE 100.0*Flagged/Eligible END;
    UPDATE #detector SET EmitMode = CASE WHEN Flagged=0 THEN 'none' WHEN FlaggedPct>20.0 THEN 'aggregate' ELSE 'individual' END;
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

    /*-- 10. ASSERTIONS ---------------------------------------------------*/
    IF OBJECT_ID('tempdb..#assert') IS NOT NULL DROP TABLE #assert;
    CREATE TABLE #assert (AssertionId VARCHAR(20), Metric VARCHAR(60), ScopeLabel NVARCHAR(300),
        Value DECIMAL(18,2), Rank_ INT NULL, OfN INT NULL, ComparatorValue DECIMAL(18,2) NULL,
        VsComparatorPP DECIMAL(9,2) NULL, Direction VARCHAR(10) NULL, Caveat NVARCHAR(400) NULL);

    INSERT #assert VALUES ('A-GAPS','coverage_gaps',N'tenant',@gapTotal,NULL,NULL,NULL,NULL,NULL,
        CASE WHEN @qualifying = 0
             THEN CONCAT(N'NOT ASSESSED - no group of similar locations has the ', @MinPeers, N' needed, so nothing was compared. Never present 0 as "no gaps found"')
             ELSE N'review candidates - no applicability-rules table exists; a genuine exemption can explain any single gap' END);

    IF (SELECT EmitMode FROM #detector WHERE Detector='coverage_gap') = 'individual'
        INSERT #assert
        SELECT TOP 5 'A-GAP-' + CAST(ROW_NUMBER() OVER (ORDER BY Gaps DESC) AS VARCHAR(5)),
               'coverage_gaps', BranchName, Gaps, GapRank,
               (SELECT COUNT(*) FROM #rows WHERE Gaps > 0), NULL, NULL, NULL,
               CASE WHEN GapsReducedConfidence > 0
                    THEN CONCAT(N'', GapsReducedConfidence, N' of these are S&E-Act obligations - reduced confidence: a store in an unscheduled town may lawfully lack them')
                    ELSE N'review candidates' END
        FROM #rows WHERE Gaps > 0 ORDER BY Gaps DESC;
    ELSE IF (SELECT EmitMode FROM #detector WHERE Detector='coverage_gap') = 'aggregate'
        INSERT #assert
        SELECT 'A-GAP-AGG','branches_with_gaps',N'tenant',Flagged,NULL,Eligible,NULL,FlaggedPct,NULL,
               N'aggregate - gaps are a tenant-wide pattern; check whether a whole obligation set was never rolled out'
        FROM #detector WHERE Detector='coverage_gap';

    /*  The single most useful row: which obligation is missing from the most stores. */
    INSERT #assert
    SELECT TOP 1 'A-TOPOBL','stores_missing_obligation', ActName,
           COUNT(DISTINCT BranchID), NULL, NULL, NULL, NULL, NULL,   -- [v3] locations, not (location, compliance) pairs
           CASE WHEN MAX(IsShopsAct)=1 THEN N'S&E-Act obligation - reduced confidence' ELSE NULL END
    FROM #gap GROUP BY ActName ORDER BY COUNT(DISTINCT BranchID) DESC, COUNT(*) DESC;

    IF (SELECT EmitMode FROM #detector WHERE Detector='under_configured') = 'individual'
        INSERT #assert
        SELECT TOP 5 'A-UNDER-' + CAST(ROW_NUMBER() OVER (ORDER BY PctOfPeerMedian) AS VARCHAR(5)),
               'pct_of_peer_median', BranchName, PctOfPeerMedian, NULL, NULL,
               PeerMedianObligations, PctOfPeerMedian - 100.0, 'worse',
               N'headcount is unavailable - a small-format store may lawfully carry fewer obligations'
        FROM #rows WHERE UnderConfigured = 1 ORDER BY PctOfPeerMedian;
    ELSE IF (SELECT EmitMode FROM #detector WHERE Detector='under_configured') = 'aggregate'
        INSERT #assert
        SELECT 'A-UNDER-AGG','under_configured_branches',N'tenant',Flagged,NULL,Eligible,NULL,FlaggedPct,NULL,
               N'aggregate - likely a format or headcount pattern rather than per-store misses'
        FROM #detector WHERE Detector='under_configured';

    SELECT 'assertions' AS ResultSet, * FROM #assert;

    /*-- 11. FINDINGS - every one carries the review-candidate guard ---------*/
    IF OBJECT_ID('tempdb..#find') IS NOT NULL DROP TABLE #find;
    CREATE TABLE #find (FindingId VARCHAR(20), Severity VARCHAR(10), Headline NVARCHAR(400),
                        AssertionIds VARCHAR(400), NarrativeGuard NVARCHAR(400) NULL);
    DECLARE @guard NVARCHAR(400) =
        N'Present as items to REVIEW, never as violations or missing compliances. No applicability rules table exists; a lawful exemption can explain any gap.';

    INSERT #find
    SELECT 'F-GAP','high',
           CONCAT(N'', CAST(Value AS INT), N' gaps: a Labour compliance that nearly all similar locations have is not set up at a location (one compliance missing at one location = one gap)'),
           'A-GAPS', @guard
    FROM #assert WHERE AssertionId='A-GAPS' AND Value > 0;

    INSERT #find
    SELECT 'F-TOPOBL','high',
           CONCAT(N'At least one compliance under "', ScopeLabel, N'" is set up at nearly all similar locations but not at ', CAST(Value AS INT), N' location(s)'),
           'A-TOPOBL', @guard
    FROM #assert WHERE AssertionId='A-TOPOBL';

    INSERT #find
    SELECT 'F-GAP-AGG','medium',
           CONCAT(N'', CAST(Value AS INT), N' of ', OfN, N' peer-comparable locations (', VsComparatorPP, N'%) show coverage gaps'),
           'A-GAP-AGG', @guard
    FROM #assert WHERE AssertionId='A-GAP-AGG';

    INSERT #find
    SELECT 'F-UNDER-AGG','medium',
           CONCAT(N'', CAST(Value AS INT), N' of ', OfN, N' locations (', VsComparatorPP, N'%) carry materially fewer obligations than their peers'),
           'A-UNDER-AGG',
           N'Headcount is unavailable; small-format locations may lawfully carry fewer obligations. Present as a configuration review, not a shortfall.'
    FROM #assert WHERE AssertionId='A-UNDER-AGG';

    SELECT 'findings' AS ResultSet, * FROM #find;

    /*-- 12. DATA QUALITY - the declared limits of the method ---------------*/
    /*  [ADDED 2026-09-10, handoff] AppliesToMetric binds each declaration to the value it
        constrains, so the narrative layer can look it up instead of inferring it. Some caveats
        exist ONLY here - attached to no assertion and no finding. */
    SELECT 'data_quality' AS ResultSet, Issue,
           CASE Issue
                   WHEN 'review_candidates_only'               THEN 'Gaps'
                   WHEN 'nothing_compared'                     THEN 'Gaps'
                   WHEN 'small_group_limit'                    THEN 'PeerGroupsQualifying'
                   WHEN 'no_labour_access'                     THEN 'LeafBranchesInScope'
                   WHEN 'compliance_types'                     THEN 'LabourObligations'
                   WHEN 'headcount_unavailable'                THEN 'Gaps'
                   WHEN 'shops_act_area_mechanism'             THEN 'GapsReducedConfidence'
                   WHEN 'unknown_node_types'                   THEN 'UnknownNodeType'
                   WHEN 'peer_groups_too_small'                THEN 'PeerGroupsTooSmall'
                   WHEN 'recent_state_amendments'              THEN 'Gaps'
                   WHEN 'branch_store_labelling'               THEN 'LeafBranchesInScope'
                   ELSE NULL END AS AppliesToMetric,
           Detail FROM (
        SELECT 'review_candidates_only' AS Issue,
               N'Every gap is an inference from peer configuration, not a confirmed obligation. No statutory-applicability rules table exists.' AS Detail
        UNION ALL
        SELECT 'headcount_unavailable',
               N'Employee headcount is not supplied by the customer. Establishment class (NodeType) is the proxy; threshold-bearing obligations (creche, canteen, contract labour, welfare officer) are excluded rather than flagged.'
        UNION ALL
        SELECT 'shops_act_area_mechanism',
               N'Shops & Establishments Acts apply by scheduled area in UP, Bihar, Jharkhand, Karnataka, Delhi and MP/CG, and statewide only in Maharashtra and Gujarat. Gaps in S&E-derived obligations are emitted at reduced confidence.'
        UNION ALL
        SELECT 'unknown_node_types',
               CONCAT(N'', (SELECT COUNT(*) FROM #branch WHERE Class='unknown'),
                      N' leaf branch(es) carry a Type absent from NodeType and were excluded from comparison.')
        WHERE EXISTS (SELECT 1 FROM #branch WHERE Class='unknown')
        UNION ALL
        SELECT 'peer_groups_too_small',
               CONCAT(N'', (SELECT COUNT(*) FROM #group WHERE Peers < @MinPeers),
                      N' (state, class) group(s) have fewer than ', @MinPeers, N' peers and were not compared.')
        WHERE EXISTS (SELECT 1 FROM #group WHERE Peers < @MinPeers)
        UNION ALL
        SELECT 'recent_state_amendments',
               N'Gujarat and Delhi restricted their S&E Acts to 20+ employees in 2026. Configured absences there may be recent and lawful.'
        UNION ALL
        SELECT 'branch_store_labelling',
               N'NodeType Branch and Store are used interchangeably in reference data and are treated as one class.'
        UNION ALL
        SELECT 'nothing_compared',
               CONCAT(N'No group of similar locations (same state, same kind of location) has at least ', @MinPeers,
                      N' locations with Labour compliances, so no comparison was made. 0 gaps means not assessed, not that everything is in place.')
        WHERE @qualifying = 0
        UNION ALL
        SELECT 'small_group_limit',
               CONCAT(N'', (SELECT COUNT(*) FROM #group WHERE Peers >= @MinPeers AND Peers * (1 - @CoverageThreshold) < 1),
                      N' compared group(s) are too small for the ', CAST(100 * @CoverageThreshold AS DECIMAL(4,0)),
                      N'% rule to flag a compliance missing at one location. Only the Labour count comparison applies there.')
        WHERE EXISTS (SELECT 1 FROM #group WHERE Peers >= @MinPeers AND Peers * (1 - @CoverageThreshold) < 1)
        UNION ALL
        SELECT 'no_labour_access',
               CONCAT(N'You do not have Labour access in RegTrack at ', (SELECT COUNT(*) FROM #branch WHERE HasLabourAccess = 0),
                      N' of these locations. They show 0 for that reason only.')
        WHERE EXISTS (SELECT 1 FROM #branch WHERE HasLabourAccess = 0)
        UNION ALL
        SELECT 'compliance_types', N'Counts Statutory, Statutory Checklist, Event Based and Event Based Checklist compliances together, like the RegTrack dashboard. Internal is not included.'
    ) q;

    DROP TABLE #class; DROP TABLE #branch; DROP TABLE #obl; DROP TABLE #peer; DROP TABLE #group;
    DROP TABLE #nu; DROP TABLE #gap; DROP TABLE #load; DROP TABLE #median; DROP TABLE #rows;
    DROP TABLE #detector; DROP TABLE #assert; DROP TABLE #find;
END
GO
IF CHARINDEX('[v3 2026-12-16]', OBJECT_DEFINITION(OBJECT_ID('dbo.usp_Insights_Dimension_CoverageGaps'))) > 0
    PRINT 'OK - usp_Insights_Dimension_CoverageGaps is installed in ' + DB_NAME() + '.';
ELSE
    RAISERROR('NOT INSTALLED - usp_Insights_Dimension_CoverageGaps. Check the database (vitComplianceSystem) and that this login may alter it.', 16, 1);
GO
