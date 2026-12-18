# v8 - Location, Users, Departments, Act, Licence, Entity (and BacklogAging) match RegTrack's own reports (2026-12-18)

RegTrack's **Detailed Report** is the reference (prod's site calls `Kendo_DetailedReport_Details_Pagination_2`).
Every figure these dimensions show that can also be read off that report is now counted the
report's way: **one row per due date**, with the **Performer / Reviewer / Approver that the
report prints on that row**, and the **status label the report prints**.

| # | File | Object | Replaces |
|---|---|---|---|
| 01 | `01_usp_Insights_Dimension_Location_v8.sql` | `dbo.usp_Insights_Dimension_Location` | prod copy of 2026-11-23 |
| 02 | `02_usp_Insights_Dimension_Users_v8.sql` | `dbo.usp_Insights_Dimension_Users` | prod copy of 2026-11-23 |
| 03 | `03_usp_Insights_Dimension_Departments_v8.sql` | `dbo.usp_Insights_Dimension_Departments` | prod copy of 2026-11-23 |
| 04 | `04_usp_Insights_Dimension_Act_v8.sql` | `dbo.usp_Insights_Dimension_Act` | prod copy of 2026-11-23 |
| 05 | `05_tvfInsightsLatestStatus_v8.sql` | `dbo.tvfInsightsLatestStatus` | prod copy of 2026-10-08 |
| 06 | `06_usp_Insights_Dimension_Licence_v8.sql` | `dbo.usp_Insights_Dimension_Licence` | prod copy of 2026-11-24 |
| 07 | `07_usp_Insights_Dimension_Entity_v8.sql` | `dbo.usp_Insights_Dimension_Entity` | prod copy of 2026-11-24 |

BacklogAging needs no file: prod's and UAT's copies already match the Detailed Report (below).

Base: the copies **live on prod** on 2026-12-18 (prod patch 2026-11-23, FIX 1-3), not the
older repo copies (`sql/v3-production-deploy`, `sql/v2`). No new function, no change to
`tvfInsightsOverdueSchedules`. Result sets and columns are unchanged, except that Act adds
`LargestRegulatorInstances`, which the app and the Act prompt already expect. The C# code and
the prompts need no change.

## The flow (all four procedures)

```
EntitiesAssignment (user's branch x category pairs, active branches)
  -> #inst   compliances in scope: not deleted, visible, act not deleted,
             at least one RoleID 3 user of this customer who is not deleted
  -> #occ    due dates in the period: IsActive = 1, IsUpcomingNotDeleted = 1,
             newest transaction exists and has a known status          (= report rows)
  -> #ovdocc overdue: tvfInsightsOverdueSchedules (newest status Open, due before today)
  -> #occdr  [v8] per due date, as the report prints it  (Location, Users, Departments):
               Performer = Performerid on the due date (user of this customer, not deleted;
                           a deleted user leaves it empty)
                           else the assigned RoleID 3 user whose name sorts last (MAX(name))
               Reviewer  = same with Reviewerid / RoleID 4
               Approver  = same with Approverid / RoleID 6      (Users, Departments)
               Status    = newest transaction (Dated, then ID):
                           Open -> Overdue / Due today / Upcoming
                           2,3,11,16,18 Pending For Review | 6,8 Rejected | 10 In Progress
                           4 Closed Timely | 5 Closed Delayed
                           7,9 Closed Timely if StatusChangedOn <= due date, else Closed Delayed
                           15 Not Applicable | 17 Not Complied
               Close date = StatusChangedOn
  -> rows    every count below is a COUNT over due dates
```

## What changed, figure by figure

**Location** (one row per location)

| Figure | Before | Now (= Detailed Report) |
|---|---|---|
| Instances, Overdue | due dates | unchanged (already matched) |
| ImprisonmentInstances / Overdue | compliances | due dates with an imprisonment compliance / of those, overdue |
| CriticalInstances | compliances | due dates with risk Critical |
| DistinctPerformers / Reviewers | assignment table, any user | different people in the report's Performer / Reviewer column |
| ClosureEventsLifetime | every completed transaction | due dates Closed Timely or Closed Delayed |
| TenantCompletedEvents / OnTime / Pct | lifetime transactions (95.4 on Lumax) | closed due dates of the period / Closed Timely / % |
| TenantIsOnboarding | median closure ratio < 1 (said Lumax was new) | customer created less than 365 days before the report date |
| Notes | "BA sign-off ... pending" | removed; the counting note says what is per due date |

**Users** (one row per person)

| Figure | Before | Now (= Detailed Report) |
|---|---|---|
| PerformerInstances / ReviewerInstances | Performerid / Reviewerid even for deleted users | due dates where the person is in that column |
| OtherRoleInstances | assignment roles other than 3 and 4 | due dates where the person is Approver and not also Performer/Reviewer |
| Instances, Overdue | | due dates where the person is in any of the three columns |
| ImprisonmentInstances / Overdue, BranchesCovered | compliances assigned | the person's own due dates |
| CompletedEvents / OnTimeEvents | every completed transaction of assigned compliances | the person's due dates as Performer, Closed Timely + Closed Delayed / Closed Timely |
| MedianDaysEarlyLate (+ counts) | record date (`Dated`) - due date | the report's Close Date - due date |
| A-CONC (top ten share) | compliances | due dates |
| A-SOLEREV / F-SOLEREV | "7,678 of 7,678 depend on a single reviewer" | removed (one reviewer per compliance is the design); `InstancesWithSoleReviewer` still returned |

**Departments** (one row per department)

| Figure | Before | Now (= Detailed Report) |
|---|---|---|
| Instances, Overdue, BranchesCovered, UnassignedInstances | due dates | unchanged (already matched) |
| ImprisonmentInstances / Overdue | compliances | due dates |
| CriticalInstances | compliances | due dates with risk Critical |
| DistinctUsers | everyone on the assignment table, any role | different people in the report's Performer, Reviewer and Approver columns |

**Act** (one row per act)

| Figure | Before | Now (= Detailed Report) |
|---|---|---|
| Instances, Overdue, BranchesCovered | due dates | unchanged (already matched) |
| ImprisonmentInstances / Overdue | compliances | due dates |
| Largest regulator (A-REG) | "regulator 60" = the "NA / Not Applicable" placeholder (41.2% on Lumax) | the largest real regulator, by name (Lumax: Ministry of Electronics and Information Technology, 7.4%) |
| LargestRegulatorInstances | not returned (the app got an empty value) | due dates under that regulator |
| Note regulator_not_recorded | - | due dates under acts with no real regulator |

Not in the Detailed Report and therefore unchanged: logins, engagement bands, detectors,
peer-state medians, location tree, ownership notes, act-by-state spread, adoption lag.

## 05-07 and BacklogAging

**05 tvfInsightsLatestStatus.** Prod's copy (2026-10-08) JOINs `ComplianceAssignment` RoleID 3,
so a compliance with two performer rows returns every due date twice: 323 compliances of 25
customers on prod (customer 522: 50,907 rows for 49,521 due dates). Every reader of
`tvfInsightsOverdueSchedules` saw those twice. 05 makes the JOIN an EXISTS - same filter, one
row per due date. 01-04 and 07 also take overdue due dates DISTINCT, so they are right with or
without 05. UAT's copy has no performer filter at all; installing 05 there is safe.

**06 Licence** (reference: `SP_LicenseMyReport_V2`, user's licence role, 'S', period as
dd-mm-yyyy). Prod's copy already matched; UAT still runs an older copy that filters the period on
the end date only (16 of 24 cases differ). One change: a licence counts only if its type is a
live row of `Lic_tbl_LicenseType_Master`, as in the licence report. Before, a type missing from
the master threw 51161 and refused the whole report (UAT tenant 5, admin user 35). Such
licences (and untyped or retired-type ones) are now left out and declared in the new note
`licence_type_not_in_master`. On prod that is 1 licence.

**07 Entity.** Prod's copy already matched for DirectInstances, SubtreeInstances and
SubtreeOverdue; UAT's older copy (2026-10-05, without the 2026-11-23 fixes) differs on every
tenant. Change: SubtreeImprisonment counts due dates of imprisonment compliances, not
compliances, like Location, Departments, Act and Users.

**BacklogAging** counts overdue due dates (DISTINCT) by financial year of the due date. Checked
against the Detailed Report (all periods, status Overdue, four types): UAT 1285, 5, 29, 1283,
1105, 1355 - all three buckets equal for both copies.

## New error codes

| Code | Procedure | Condition |
|---|---|---|
| 51033 | Location | an open due date in the past is not in the overdue set |
| 51034 | Location | the per-due-date table lost or doubled due dates |
| 51105 | Users | an open due date in the past is not in the overdue set |
| 51106 | Users | the per-due-date table lost or doubled due dates |
| 51083 | Departments | the per-due-date table lost or doubled due dates |
| 51084 | Departments | an open due date in the past is not in the overdue set |

The "open due date in the past" checks rely on `tvfInsightsOverdueSchedules` counting a
deactivated performer, as prod's copy (2026-11-24) does. UAT's copy (2026-09-29) still asks for
an active performer; on 2026-12-18 only customer 1276 had such due dates on UAT (2), and no
user there has branch access, so no UAT report can hit it.

## How it was checked (2026-12-18)

Script: `scratchpad/ul/rec.py`. It loads each file as a temporary procedure (`#p`), runs it and
the Detailed Report (`Kendo_DetailedReport_Details_Pagination_2`, Statutory + Statutory
Checklist + Event Based + Event Based Checklist added up), rebuilds every figure above from the
report's own rows, and compares them row by row. Everything is rolled back; nothing is installed.

| Where | Users x periods | Location, Users | Departments, Act |
|---|---|---|---|
| UAT | 1285/11425, 5/38, 29/645, 1283/11384, 1105/12022, 1355/13086 x Apr-Jun 2026, Oct-Dec 2026, FY 2025-26 | 0 differences (18 of 18, temporary and installed copies) | 0 differences (18 of 18) |
| Prod (read-only) | Lumax 1096 / 15041 x Apr-Jun 2026 | 0 differences except two cells (below) | 0 differences except one cell (below) |
| UAT, installed 01-04 | 10 more customers (1425, 1424, 1275, 1185, 1380, 23, 1279, 1059, 1423, 1363) x Apr-Jun 2026, FY 2025-26 | 0 differences except customer 1279 (two accounts named "Reviewer Kent") | 0 differences (20 of 20) |

| Where | Check | Result |
|---|---|---|
| UAT | 06 Licence vs `SP_LicenseMyReport_V2`: 10 users (tenants 5, 29, 1285, 1355, 1425; CADMN and MGMT) x all time, FY 2026-27, FY 2025-26, Apr-Jun 2026; every type x status column and BranchesCovered | 40 of 40 equal |
| UAT | 07 Entity per node: DirectInstances, SubtreeInstances, SubtreeOverdue, SubtreeImprisonment; the 6 users x 3 periods above + 9 more customers x FY 2025-26 | 27 of 27 equal |
| UAT | BacklogAging buckets vs Detailed Report overdue, 6 customers | 6 of 6 equal |
| Prod | BacklogAging, Lumax 1096 / 15041 (report read one financial year at a time) | 8,633 overdue = 5,181 / 2,159 / 1,293, equal |
| Prod | 05: customer 522, function body with EXISTS | 49,521 rows = 49,521 due dates |

Lumax, Apr-Jun 2026: 10,750 due dates, 1,205 overdue, 7,862 closed of which 7,291 Closed
Timely (92.7%) - procedure and report agree. The procedure live on prod gave 140,794 / 134,357
(lifetime transactions, 95.4%) and said the customer was recently onboarded.

The three cells: Lumax has two people with two accounts each under the same name (Aniket
Nilekar 59812 / 97974, Manoj Kumar 41457 / 59671). The report shows names only, so a
name-based count merges them; the procedures count accounts. Location 64346: 7 reviewer
accounts, 6 names. Aniket Nilekar: branches counted per account. Department 1556: both Aniket
Nilekar accounts work there, 10 accounts, 9 names. Not a defect.

## Install

Run 01-07 in `vitComplianceSystem` (each is `CREATE OR ALTER`, ASCII only), 05 first, the rest in
any order. No redeploy is needed. On UAT 01-04 were installed on 2026-12-18 (12:41); they changed
after that (overdue taken DISTINCT) - re-run them too.

## Rollback

`rollback/` holds the exact copy that was live on prod on 2026-12-18 for each object:
`usp_Insights_Dimension_<name>_prod_2026-11-23.sql` (01-04), `..._prod_2026-11-24.sql` (06, 07),
`tvfInsightsLatestStatus_prod_2026-10-08.sql` (05).
