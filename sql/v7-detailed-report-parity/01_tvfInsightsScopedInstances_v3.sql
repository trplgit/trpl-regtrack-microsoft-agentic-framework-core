/*===========================================================================
  RegTrack Insights - v3 (2026-12-15): risk level as RegTrack shows it
  Object : dbo.tvfInsightsScopedInstances
  Base   : sql/v2/36 (the definition UAT runs)
  Change : RiskType = COALESCE(ComplianceInstance.Risk, Compliance.RiskType).
           v2 returned the master value only and ignored a risk level the
           customer set on its own compliance. Rows returned are unchanged.

  Why : Kendo_DetailedReport_Pagination reads COALESCE(CI.Risk, CM.RiskType).
        The free monthly loader (sql/v4-free-tier-detailed-report/34) already
        does the same.
  Here and not only in the Risk procedure: the narrative agent's lookup table
  (ReadOnlySqlFetchTool #scoped) reads RiskType from this function, so the text
  and the table would otherwise disagree.

  Also corrected by this file: CriticalInstances in Nature and Departments.
  NOT corrected (they read Compliance.RiskType themselves): Location,
  ForwardRisk, FreeDigestAggregates.

  CAUTION, production: its copy had the EventFlag line commented out
  (sql/v5 README, "Still open"). Installing this file there turns it back on.

  Error block: none.
  Rollback   : re-run sql/v2/36_tvfInsightsScopedInstances_eventflag_v2.sql
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER FUNCTION dbo.tvfInsightsScopedInstances (@UserID INT, @CustomerID INT)
RETURNS TABLE
AS
RETURN
(
    SELECT
        i.ID                    AS ComplianceInstanceID,
        i.CustomerBranchID      AS BranchID,
        a.ComplianceCategoryId  AS CategoryId,
        i.ComplianceID,
        -- [v3 2026-12-15] RegTrack's Detailed Report: the risk set on the customer's own
        -- compliance wins; the master risk is only the fallback.
        COALESCE(i.Risk, c.RiskType) AS RiskType,
        c.Imprisonment,
        c.NatureOfCompliance,
        c.ComplianceType,
        a.ID                    AS ActID
    FROM ComplianceInstance i
    JOIN CustomerBranch cb ON cb.ID = i.CustomerBranchID
    JOIN Compliance     c  ON c.ID  = i.ComplianceID
    JOIN Act            a  ON a.ID  = c.ActID
    -- 2-D scope constraint: BOTH branch AND category must match
    JOIN dbo.tvfInsightsScopePairs(@UserID, @CustomerID) sp
         ON sp.BranchID   = i.CustomerBranchID
        AND sp.CategoryId = a.ComplianceCategoryId
    WHERE cb.CustomerID = @CustomerID
      AND cb.IsDeleted = 0 AND cb.Status = 1
      AND i.IsDeleted   = 0
      AND c.IsDeleted   = 0
      -- [v2 2026-09-29] RegTrack parity: act not deleted, compliance visible, active performer
      AND a.IsDeleted   = 0
      AND (c.ComplinceVisible = 1 OR c.ComplinceVisible IS NULL)   -- [TRAP] column misspelled in the schema
      -- [ADDED 2026-10-01] RegTrack excludes EventFlag=1 compliance from both 'Statutory' and
      -- 'Statutory Checklist' (it becomes 'Event Based'/'Event Based Checklist' instead) - see
      -- this file's own header for the real RegTrack SP reference and the live tenant proof.
      AND c.EventFlag IS NULL
      AND EXISTS (SELECT 1 FROM ComplianceAssignment ca
                  JOIN [User] u ON u.ID = ca.UserID
                  WHERE ca.ComplianceInstanceID = i.ID AND ca.RoleID = 3
                    AND u.CustomerID = @CustomerID AND u.IsDeleted = 0 AND u.IsActive = 1)
);
GO
IF CHARINDEX('[v3 2026-12-15]', OBJECT_DEFINITION(OBJECT_ID('dbo.tvfInsightsScopedInstances'))) > 0
    PRINT 'OK - tvfInsightsScopedInstances is installed in ' + DB_NAME() + '.';
ELSE
    RAISERROR('NOT INSTALLED - tvfInsightsScopedInstances. Check the database (vitComplianceSystem) and that this login may alter it.', 16, 1);
GO
