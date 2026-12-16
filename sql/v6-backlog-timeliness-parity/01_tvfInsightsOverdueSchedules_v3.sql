-- DO NOT INSTALL (2026-12-16). Risk and Nature now count event-based compliances and read overdue from this
-- function; installing this file would drop those from their Overdue. Kept for reference only.
SET NOEXEC ON;
GO
/*===========================================================================
  RegTrack Insights - v3 (2026-12-15): overdue excludes event-based compliance
  Object : dbo.tvfInsightsOverdueSchedules
  Base   : sql/v2/03 (identical to what UAT runs, hash-checked 2026-12-15)
  Change : one added line, c.EventFlag IS NULL.
  Why    : sql/v2/36 (2026-10-01) took event-based compliance out of
           tvfInsightsScopedInstances, so every other dimension counts RegTrack's
           Statutory + Statutory CheckList tabs. BacklogAging scopes by
           (branch, category) pairs only and never got that rule, so it still
           added the Event Based tabs. The Event report covers those.
  Proof  : UAT, user 11425 / tenant 1285, 2026-12-15 - 3,789 before, 3,619 after;
           RegTrack Detailed Report (All Period, Overdue, Statutory + Statutory
           CheckList) shows 3,619.
  Rollback: re-run sql/v2/03_tvfInsightsOverdueSchedules_v2.sql
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER FUNCTION dbo.tvfInsightsOverdueSchedules (@CustomerID INT, @AsOf DATETIME)
RETURNS TABLE
AS
RETURN
(
    /*  The canonical overdue predicate. Built on tvfInsightsLatestStatus.

        [v2 2026-09-29] Same rule as RegTrack's own Detailed Report
        (Kendo_DetailedReport_Pagination): a due date is 'Overdue' when its
        latest status is Open (dictionary v2 flags only status 1) AND it is due
        strictly before today. Due today is RegTrack's 'DueToday', not overdue.
        A due date with NO transaction at all is not overdue - RegTrack does not
        list it (replaces the earlier "never-touched = overdue" rule). Its
        obligation must have an active performer, as in RegTrack.

        Still FAIL-CLOSED on unknown: a status absent from the dictionary never
        joins, so it is excluded rather than guessed.                          */
    SELECT
        ls.ComplianceInstanceID,
        ls.ComplianceScheduleOnID,
        ls.CustomerBranchID,
        a.ComplianceCategoryId      AS CategoryId,
        ls.StatusId,
        ls.ScheduleOn,
        CAST(0 AS BIT) AS NeverTouched   -- [v2] never-touched due dates are no longer overdue (RegTrack does not list them)
    FROM dbo.tvfInsightsLatestStatus(@CustomerID, @AsOf) ls
    JOIN Compliance c ON c.ID = ls.ComplianceID          -- IsDeleted already applied upstream
    JOIN Act        a ON a.ID = c.ActID AND a.IsDeleted = 0
    JOIN dbo.vInsightsStatusCurrent d ON d.StatusId = ls.StatusId
    -- [v2 2026-09-29] RegTrack: 'Overdue' = latest status Open (dictionary v2 flags only status 1)
    -- AND due strictly before today (due today is 'DueToday', not overdue).
    WHERE d.OverdueEligible = 1
      AND ls.ScheduleOn < CAST(@AsOf AS DATE)
      AND (c.ComplinceVisible = 1 OR c.ComplinceVisible IS NULL)
      AND c.EventFlag IS NULL   -- [v3 2026-12-15] Statutory + Statutory CheckList only, same as tvfInsightsScopedInstances
      -- [v2] RegTrack lists a due date only when its obligation has an active performer.
      -- Here as well as in tvfInsightsScopedInstances: some callers (BacklogAging) scope
      -- by (branch, category) pairs only and never read the scoped-instance function.
      AND EXISTS (SELECT 1 FROM ComplianceAssignment ca
                  JOIN [User] u ON u.ID = ca.UserID
                  WHERE ca.ComplianceInstanceID = ls.ComplianceInstanceID AND ca.RoleID = 3
                    AND u.CustomerID = @CustomerID AND u.IsDeleted = 0 AND u.IsActive = 1)
);
GO
PRINT 'tvfInsightsOverdueSchedules (v3, event-based excluded 2026-12-15) installed.';
GO

SET NOEXEC OFF;
GO
