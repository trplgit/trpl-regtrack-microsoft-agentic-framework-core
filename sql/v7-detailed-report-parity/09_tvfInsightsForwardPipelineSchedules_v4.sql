/*===========================================================================
  RegTrack Insights - v4 (2026-12-16): next 90 days, all four statutory types
  Object : dbo.tvfInsightsForwardPipelineSchedules
  Base   : sql/v2/46 (v3, what UAT runs)
  Change : one line removed, `c.EventFlag IS NULL`, so Event Based and Event
           Based Checklist count together with Statutory and Statutory
           Checklist, like the RegTrack dashboard. Internal stays out.
  Used by: usp_Insights_Dimension_ForwardPipeline only (that file is unchanged).

  Same as RegTrack: the four Detailed Report runs added up, due today to 90 days
  ahead, status Upcoming or DueToday.

  Error block: none.
  Rollback   : re-run sql/v2/46_tvfInsightsForwardPipelineSchedules_v3.sql
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER FUNCTION dbo.tvfInsightsForwardPipelineSchedules (@CustomerID INT, @AsOf DATETIME)
RETURNS TABLE
AS
RETURN
(
    /*  Due dates in the next 90 days (today included - RegTrack's DueToday is
        upcoming, not overdue) whose latest status is Open, over the same estate
        as tvfInsightsScopedInstancesAllTypes. The caller adds the user's (branch,
        category) scope pairs. */
    SELECT
        i.ID                        AS ComplianceInstanceID,
        cso.ID                      AS ComplianceScheduleOnID,
        i.CustomerBranchID,
        a.ComplianceCategoryId      AS CategoryId,
        lt.StatusId,
        cso.ScheduleOn,
        CAST(CASE WHEN lt.ID IS NULL THEN 1 ELSE 0 END AS BIT) AS NeverTouched
    FROM ComplianceScheduleOn cso
    JOIN ComplianceInstance   i   ON i.ID  = cso.ComplianceInstanceID AND i.IsDeleted = 0
    JOIN CustomerBranch       cb  ON cb.ID = i.CustomerBranchID
                                 AND cb.CustomerID = @CustomerID AND cb.IsDeleted = 0 AND cb.Status = 1
    JOIN Compliance           c   ON c.ID  = i.ComplianceID AND c.IsDeleted = 0
    JOIN Act                  a   ON a.ID  = c.ActID
    /*  [PERF] explicit latest-status seek on IX_CT_CSO_Dated_ID - never the view */
    OUTER APPLY (SELECT TOP 1 t.StatusId, t.ID
                 FROM ComplianceTransaction t
                 WHERE t.ComplianceScheduleOnID = cso.ID
                 ORDER BY t.Dated DESC, t.ID DESC) lt
    LEFT JOIN dbo.vInsightsStatusCurrent d ON d.StatusId = lt.StatusId
    WHERE cso.IsActive  = 1
      AND cso.IsUpcomingNotDeleted = 1
      AND cso.ScheduleOn >= CAST(@AsOf AS DATE)   -- [v2] due today is upcoming (RegTrack DueToday), not overdue
      AND cso.ScheduleOn <= DATEADD(DAY, 90, @AsOf)
      AND d.OverdueEligible = 1   -- [v2] Open only; RegTrack does not list due dates with no transaction
      -- [v3 2026-10-27] the same estate as sql/v7 05 tvfInsightsScopedInstancesAllTypes
      AND a.IsDeleted = 0
      AND (c.ComplinceVisible = 1 OR c.ComplinceVisible IS NULL)   -- [TRAP] column misspelled in the schema
      -- [v4 2026-12-16] no EventFlag condition: all four statutory types, like the RegTrack dashboard
      AND EXISTS (SELECT 1 FROM ComplianceAssignment ca
                  JOIN [User] u ON u.ID = ca.UserID
                  WHERE ca.ComplianceInstanceID = i.ID AND ca.RoleID = 3
                    AND u.CustomerID = @CustomerID AND u.IsDeleted = 0 AND u.IsActive = 1)
);
GO
IF CHARINDEX('[v4 2026-12-16]', OBJECT_DEFINITION(OBJECT_ID('dbo.tvfInsightsForwardPipelineSchedules'))) > 0
    PRINT 'OK - tvfInsightsForwardPipelineSchedules is installed in ' + DB_NAME() + '.';
ELSE
    RAISERROR('NOT INSTALLED - tvfInsightsForwardPipelineSchedules. Check the database (vitComplianceSystem) and that this login may alter it.', 16, 1);
GO
