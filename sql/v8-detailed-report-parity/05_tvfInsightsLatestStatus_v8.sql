/*===========================================================================
  RegTrack Insights - v8 (2026-12-18): latest status, one row per due date
  Object : dbo.tvfInsightsLatestStatus
  Base   : the copy live on prod on 2026-12-18 (changed there 2026-10-08)

  Why    : prod's copy JOINs ComplianceAssignment (RoleID 3) to keep only compliances that have a
           performer. A compliance with two performer rows then returns every due date TWICE.
           On 2026-12-18 that was 323 compliances of 25 customers on prod. Everything reading
           overdue through tvfInsightsOverdueSchedules (Location, Users, Departments, Risk, Nature,
           BacklogAging, ...) counted those due dates twice, or refused to publish when its own
           reconciliation caught the doubling.
  Change : the JOIN becomes EXISTS - the same filter (a RoleID 3 assignment exists), one row per
           due date. Nothing else changes. UAT's copy (2026-09-08) has no performer filter at all;
           this file is for prod. On UAT it would add the performer filter, which every caller
           already applies, so it is safe there too.
  Rollback: rollback/tvfInsightsLatestStatus_prod_2026-10-08.sql
===========================================================================*/
SET NOCOUNT ON;
GO
CREATE OR ALTER FUNCTION dbo.tvfInsightsLatestStatus (@CustomerID INT, @AsOf DATETIME)
RETURNS TABLE
AS
RETURN
(
    /*  Every active, not-deleted schedule of the tenant's OPERATING branches, with its latest
        status. PAST-DUE ONLY (ScheduleOn <= @AsOf) - the forward window is a different
        population served by the forward-pipeline function.

        Some past-due schedules have NO transaction row at all; they come back with
        StatusId = NULL AND LatestTransactionId = NULL. They are not overdue (see
        tvfInsightsOverdueSchedules, v2 2026-09-29).

        [v8 2026-12-18] The compliance must have a performer (RoleID 3) - tested with EXISTS,
        so a compliance with two performers still returns each due date once.            */
    SELECT
        cso.ID                      AS ComplianceScheduleOnID,
        i.ID                        AS ComplianceInstanceID,
        i.CustomerBranchID,
        i.ComplianceID,
        cso.ScheduleOn,
        lt.StatusId,
        lt.ID                       AS LatestTransactionId    -- NULL = no transaction EVER
    FROM ComplianceScheduleOn cso
    JOIN ComplianceInstance i  ON i.ID  = cso.ComplianceInstanceID AND i.IsDeleted = 0
    JOIN CustomerBranch     cb ON cb.ID = i.CustomerBranchID
                              AND cb.CustomerID = @CustomerID AND cb.IsDeleted = 0 AND cb.Status = 1
    JOIN Compliance         c  ON c.ID  = i.ComplianceID AND c.IsDeleted = 0   -- the ESTATE definition, Sec.1.1
    OUTER APPLY (SELECT TOP 1 t.StatusId, t.ID
                 FROM ComplianceTransaction t
                 WHERE t.ComplianceScheduleOnID = cso.ID
                 ORDER BY t.Dated DESC, t.ID DESC) lt
    WHERE cso.IsActive = 1
      AND cso.IsUpcomingNotDeleted = 1
      AND cso.ScheduleOn <= @AsOf
      AND EXISTS (SELECT 1 FROM ComplianceAssignment ca
                  WHERE ca.ComplianceInstanceID = i.ID AND ca.RoleID = 3)   -- [v8] was a JOIN
);
GO
