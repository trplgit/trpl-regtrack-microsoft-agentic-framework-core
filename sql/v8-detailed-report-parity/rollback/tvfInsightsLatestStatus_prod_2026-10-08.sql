-- Rollback: puts back the copy that was live on prod on 2026-12-18 (changed there 2026-10-08).
SET NOCOUNT ON;
GO

CREATE OR ALTER FUNCTION dbo.tvfInsightsLatestStatus (@CustomerID INT, @AsOf DATETIME)  
RETURNS TABLE  
AS  
RETURN  
(  
    /*  Every active, not-deleted schedule of the tenant's OPERATING branches,  
        with its latest status. PAST-DUE ONLY (ScheduleOn <= @AsOf) - the  
        forward window is a different population served by the forward-pipeline  
        function.  
  
        [FOUND IN PRODUCTION] Some past-due schedules have NO transaction row at  
        all. The old view's inner join hid them; this function surfaces them  
        with StatusId = NULL AND LatestTransactionId = NULL. On one tenant all  
        22 shared a single timestamp two years old - a bulk-creation artifact.  
        They are NOT the same as a transaction whose status is NULL. Use  
        LatestTransactionId to tell the two apart. BA RULING: they COUNT as  
        overdue - see tvfInsightsOverdueSchedules.                            */  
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
     join ComplianceAssignment CA on CA.ComplianceInstanceID=i.ID
    OUTER APPLY (SELECT TOP 1 t.StatusId, t.ID  
                 FROM ComplianceTransaction t  
                 WHERE t.ComplianceScheduleOnID = cso.ID  
                 ORDER BY t.Dated DESC, t.ID DESC) lt  
    WHERE CA.RoleID=3
     and cso.IsActive = 1  
      AND cso.IsUpcomingNotDeleted = 1  
      AND cso.ScheduleOn <= @AsOf  
);  
GO
