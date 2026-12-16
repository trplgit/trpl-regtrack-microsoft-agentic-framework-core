/*===========================================================================
  RegTrack Insights - v1 (2026-12-16): all four statutory Compliance Types
  Object : dbo.tvfInsightsScopedInstancesAllTypes (NEW)
  Base   : 01_tvfInsightsScopedInstances_v3.sql, minus `c.EventFlag IS NULL`

  Returns Statutory, Statutory Checklist, Event Based and Event Based
  Checklist. Internal compliances live in other tables and are never here.

  Why : the RegTrack management dashboard
        (SP_GetManagementDashboardGraphCounts_Statutory) has no EventFlag
        filter, so its totals hold all four types. Requested 2026-12-16 for
        the Risk and Nature reports.
  Why a second function: every other dimension reads
  tvfInsightsScopedInstances, and Event reports event-based ones separately.
  KEEP THE TWO IN STEP: a scope fix in 01 must be made here too.

  Read by: usp_Insights_Dimension_Risk v5, usp_Insights_Dimension_Nature v5,
  ReadOnlySqlFetchTool (Risk and Nature), source-maps risk.json, nature.json.
  The login that can SELECT tvfInsightsScopedInstances needs SELECT here too.

  Error block: none.
  Rollback   : re-run 02 and 03 first, then DROP FUNCTION dbo.tvfInsightsScopedInstancesAllTypes
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER FUNCTION dbo.tvfInsightsScopedInstancesAllTypes (@UserID INT, @CustomerID INT)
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
      -- [v1 2026-12-16] No EventFlag condition: all four statutory types are returned.
      AND EXISTS (SELECT 1 FROM ComplianceAssignment ca
                  JOIN [User] u ON u.ID = ca.UserID
                  WHERE ca.ComplianceInstanceID = i.ID AND ca.RoleID = 3
                    AND u.CustomerID = @CustomerID AND u.IsDeleted = 0 AND u.IsActive = 1)
);
GO
IF CHARINDEX('[v1 2026-12-16]', OBJECT_DEFINITION(OBJECT_ID('dbo.tvfInsightsScopedInstancesAllTypes'))) > 0
    PRINT 'OK - tvfInsightsScopedInstancesAllTypes is installed in ' + DB_NAME() + '.';
ELSE
    RAISERROR('NOT INSTALLED - tvfInsightsScopedInstancesAllTypes. Check the database (vitComplianceSystem) and that this login may alter it.', 16, 1);
GO
