# Detailed Report parity, one dimension at a time (started 2026-12-15)

Reference: `Kendo_DetailedReport_Pagination` (RegTrack's Detailed Report, Standard view).
Files 01-03 installed on UAT 2026-12-15 (18:00 IST) and re-checked there: Risk and Nature equal the standard Detailed Report in 12 of 12 runs (one row per due date). NOT on production. Run the files in number order.

| # | Dimension | File | Change | Rollback |
|---|---|---|---|---|
| 1 | Risk (shared function) | `01_tvfInsightsScopedInstances_v3.sql` | Risk level = `COALESCE(ComplianceInstance.Risk, Compliance.RiskType)`, as RegTrack | `sql/v2/36` |
| 1 | Risk | `02_usp_Insights_Dimension_Risk_v4.sql` | A due date with no known latest status is not counted, as RegTrack | `sql/v2/38` |
| 2 | Nature | `03_usp_Insights_Dimension_Nature_v4.sql` | Same due-date rule; prison-term, Critical and penalty columns count due dates, like their total | `sql/v2/39` |
| 3 | Internal | `04_usp_Insights_Dimension_Internal_v4.sql` | Internal compliances come from the user's internal access list, as RegTrack; same due-date rule on both sides; statutory side counts all four types (needs 05) | `sql/v2/44` |
| 1, 2 | Risk, Nature (new function) | `05_tvfInsightsScopedInstancesAllTypes_v1.sql` | As 01, but returns all four statutory types (Event Based too) | 02 and 03, then drop it |
| 1 | Risk | `06_usp_Insights_Dimension_Risk_v5.sql` | Counts all four types, like the dashboard | `02` |
| 2 | Nature | `07_usp_Insights_Dimension_Nature_v5.sql` | Counts all four types, like the dashboard | `03` |
| 5 | TimelinessFY | `08_usp_Insights_Dimension_TimelinessFY_v5.sql` | All four types; Approved (7, 9) timed by closing date, as RegTrack | `sql/v2/49` |
| 6 | ForwardPipeline | `09_tvfInsightsForwardPipelineSchedules_v4.sql` | All four types | `sql/v2/46` |
| 7 | EvidenceIntegrity | `10_usp_Insights_Dimension_EvidenceIntegrity_v2.sql` | All four types; by due date; the automatic Open entry no longer counts as a review step | `sql/25` |
| 8 | ForwardRisk | `11_usp_Insights_Dimension_ForwardRisk_v3.sql` | All four types; customer's own risk level; an unreachable stress bar is declared not assessed | `sql/v2/48` |
| 9 | CoverageGaps | `12_usp_Insights_Dimension_CoverageGaps_v3.sql` | All four types; nothing compared is declared, not shown as 0 gaps; no Labour access is flagged; real counts for non-comparable locations | `sql/v2/47` |
| 2 | Nature | `13_usp_Insights_Dimension_Nature_v6.sql` | Recorded penalty and interest (`ComplianceTransaction`) replace the possible-penalty and forced-closure counts | `07` |
| 3 | Internal | `14_usp_Insights_Dimension_InternalOnly_v1.sql` | New procedure: internal compliances only, by status, location, risk, category, performer, department, days overdue and repeat overdue. File 04 stays for older workers | older worker, then drop the new procedure |
| 1 | Risk | `15_usp_Insights_Dimension_Risk_v6.sql` | Every status per risk level: Pending For Review, Rejected, In Progress and the rest next to Overdue. Overdue itself is unchanged | `06` |
| 2 | Nature | `16_usp_Insights_Dimension_Nature_v7.sql` | Penalty and interest = submitted amounts only, as the dashboard; pending amounts separate | `13` |

Also in Risk: "Critical and prison-term are largely the same" is said only when 80% or more of the prison-term
compliances are Critical (SQL + `02_composition_freehand_risk_v6.md`). Risk charts use the dashboard colours (since v7) and every status is shown (`02_composition_freehand_risk_v8.md`, `05_report_html_dimension_selection_risk_v8.md`). Nature: `02_composition_freehand_nature_v8.md` and
`05_report_html_dimension_selection_nature_v8.md` (file 16).
`src/RegtrackInsights/source-maps/risk.json` goes with files 05 and 15, `nature.json` with 05 and 16.

**Production:** file 01 keeps `c.EventFlag IS NULL` active. Production's copy had it commented out
(`sql/v5` README, "Still open"), so installing 01 there also changes which compliances are counted.

## Risk: proof (UAT, 2026-12-15, temporary copies, nothing installed)

Due dates and overdue, per risk level, against the Detailed Report (Statutory + Statutory CheckList),
for 1285/11425, 1285/11416, 5/38 and 29/645 over Apr-Jun 2026, Jul-Sep 2026 and FY 2025-26:
11 of 12 equal. The twelfth (tenant 5, FY 2025-26) is 1,316 against 1,332 rows: RegTrack repeats two due
dates nine times each because their newest transactions share one timestamp. Distinct due dates are equal.

Known difference, not changed: RegTrack also lists due dates of soft-deleted compliance instances
(113 active due dates, 2 tenants on UAT, before user scope); Insights leaves them out in every dimension.

## Nature: proof (UAT, 2026-12-15, temporary copies, nothing installed)

Due dates, overdue and Critical, per nature, same users and periods as Risk:
- against `Kendo_DetailedReport_Pagination_Dynamic_Filter` (has NatureID): 9 of 12 equal. The other three are tenant 5.
- tenant 5 against the standard Detailed Report: all three equal. The filter version reads a prepared access list
  (`ComplianceCategoryMgmtUserInstance`) that did not yet hold instances 473469 and 473470; in FY 2025-26 it also
  shows 3 due dates (instances 41478, 41479, 444978) that the standard version leaves out - cause not checked.

The Detailed Report has no prison-term column. Corrected 2026-12-16: its Excel export does have Penalty
(recorded, `ComplianceTransaction.Penalty`) and Monetary Penalty (Amount) (possible fine).

## Internal: proof (UAT, 2026-12-16, temporary copy; 04 installed on UAT 2026-12-16 16:41 IST)

Due dates and overdue, statutory and internal, **per location**, against the Detailed Report (Internal + Internal
Checklist, Statutory + Statutory CheckList; one row per due date): 18 of 18 equal. Users 1285/11425, 5/38, 29/645,
1283/11384, 1105/12022, 1355/13086 over the same three periods as Risk.

- The installed version (`sql/v2/44`) used the STATUTORY access list for internal compliances. Tenant 5 user 38 has
  no internal access and saw 235 internal due dates (231 overdue) for Apr-Jun 2026; RegTrack shows 0. 293 of 358
  active management users on UAT have no internal access.
- Goes with prompts `02_composition_freehand_internal_v6.md`, `05_report_html_dimension_selection_internal_v7.md`
  and `source-maps/internal.json`.
- Not changed: a user with internal access but no statutory access (3 on UAT) is still refused (51110).
- Deleted internal instances are counted, because the Detailed Report counts them. Statutory ones are not (see Risk).

## Risk and Nature, all four types: proof (UAT, 2026-12-16, temporary copies)

Files 05-07 installed on UAT 2026-12-16 (05 at 11:37 IST) and checked there: 1285/11425 gives 613 due, 436 overdue.

Requested 2026-12-16: the RegTrack dashboard counts Statutory, Statutory Checklist, Event Based and Event Based
Checklist together (`SP_GetManagementDashboardGraphCounts_Statutory`, role MGMTALL, has no EventFlag filter).
Internal stays out. Six users, three periods each, due dates and overdue per risk level: 18 of 18 equal to the four
Detailed Report runs added up, and due dates 18 of 18 equal to the dashboard. Example 1285/11425, Apr-Jun 2026:
564 becomes 613 due, 421 becomes 436 overdue.

- Dashboard overdue can be slightly higher (437 there): it also counts Deviation Applied (status 21) and the
  interim-review statuses. The Detailed Report does not, and Insights follows the Detailed Report.
- Install 05, 06, 07 BEFORE deploying the code: the report header names the four types and the agent's lookup table
  (`ReadOnlySqlFetchTool`) reads 05 for Risk and Nature. The worker's read-only login needs SELECT on 05.
- Location, Act, Department and the others still count two types. A multi-dimension report that holds Risk or Nature
  next to them therefore shows two different totals.
- Event Based compliances are now in Risk, Nature and the Event report. Do not add those reports together.

## TimelinessFY and ForwardPipeline: proof (UAT, 2026-12-16, temporary copies; 08-09 installed on UAT 13:17 IST and checked)

Six users, against the four Detailed Report runs added up.
- TimelinessFY: on-time and total closed, this period and the same period a year earlier, Apr-Jun 2026 and
  FY 2025-26: 12 of 12 equal. Example 1285/11425, Apr-Jun 2026: 29 of 63 becomes 30 of 72.
- ForwardPipeline: next 90 days, per day group: 6 of 6 equal. Only tenant 1355 had event-based due dates
  ahead (31 becomes 33), so the change is small in today's data.
- 08 needs 05. Do NOT install `sql/v6-backlog-timeliness-parity/01`: it would remove event-based compliances
  from the Overdue of Risk and Nature.

## EvidenceIntegrity and ForwardRisk: proof (UAT, 2026-12-16, temporary copies; 10-11 installed on UAT 2026-12-16 16:46 IST)

Against the four Detailed Report runs added up, users 1285/11425, 5/38, 29/645, 1283/11384, 1105/12022, 1355/13086:
- EvidenceIntegrity (Apr-Jun 2026, FY 2025-26): closed total equals the Detailed Report; the trail split equals a
  separate count from ComplianceTransaction. 12 of 12 equal.
- ForwardRisk (next 90 days): due dates per location, distinct compliances, already overdue, Critical. 6 of 6 equal.

What was wrong in EvidenceIntegrity: RegTrack writes an automatic Open entry for a due date, so "more than one
entry" was true for nearly every closure (1285: 100%, now 62% for Apr-Jun 2026). This number is also 10% of the
holistic report's score, so that score changes too.

Open question in ForwardRisk (rule not changed): "location under stress" = overdue rate above 1.5 x the typical
location. All UAT customers tested have a typical rate so high that the bar is above 100%, so the check is declared
not assessed there. A different rule needs a business decision.

## CoverageGaps: proof (UAT, 2026-12-16, temporary copy; 12 installed on UAT 2026-12-16 16:46 IST)

The Detailed Report has no equivalent: this report compares which Labour compliances are SET UP at similar locations.
- Labour compliances per location equal a separate count from the base tables, 7 of 7 users (the six above and 29/9926).
- No UAT user tested has 10 similar locations, so nothing is compared there and the report now says so. The comparison
  itself was only exercised by lowering the limits on the temporary copy (3 locations, 25%).
- Old faults: head office and similar locations always showed 0 Labour compliances (1285: total 15, now 53, which also
  includes Event Based); 29/9926 had 103 locations flagged "nothing set up", now 9, because 119 are ones where the user
  has no Labour access; the top missing item counted (location, compliance) pairs as locations.
- Open question (rules not changed): 10 similar locations and 95%. In a group of fewer than 20, the 95% rule can never
  flag a compliance missing at one location.

## Internal, statutory side with all four types: proof (UAT, 2026-12-16, temporary copy; 04 installed on UAT 2026-12-16 16:41 IST)

Six users, three periods each, due dates and overdue, in total and per location, both sides: 18 of 18 equal to the
Detailed Report (statutory side = the four runs added up; internal side = Internal + Internal Checklist). Example
1285/11425, Apr-Jun 2026: statutory 613 due, 436 overdue (same as Risk), internal 197 due, 155 overdue.
04 now needs 05, not 01. `source-maps/internal.json`: 488 checks, 0 different.

## Nature, recorded penalties: file 13 (installed on UAT 2026-12-16 17:33 IST and checked there)

Requested 2026-12-16: show only penalties users recorded, from ComplianceTransaction.Penalty and .Interest, not what
the rule book (Compliance) says could be charged. The newest transaction of each due date is used, as in the Detailed
Report; RegTrack repeats the amount on later transactions. Checked on UAT with a separate read-only query of the same
rule, 1285/11425, Jul-Sep 2026: Appointment 1 due date, penalty 30,000, interest 20,000 (the old count was 3).
The installed procedure was run there and gives the same. On other databases install 13 before the worker; without it the
new fields are null and the prompts leave penalties out.

## Internal compliances only: file 14 (installed on UAT 2026-12-16)

Requested 2026-12-16: the Internal report compared statutory with internal compliances per location, which told a
compliance officer little. It is now about internal compliances only. Same due dates as the internal side of file 04.
- Install 14 BEFORE the worker that uses it. The new worker refuses the Internal report without it. The old worker keeps
  using file 04, which is not changed.
- Goes with `02_composition_freehand_internal_v7.md`, `05_report_html_dimension_selection_internal_v8.md` and
  `source-maps/internal.json`.
- Checked after install: 1285/11425, Jul-Sep 2026, equals a separate read-only query of the base tables (UAT, 2026-12-16): 155 due
  dates, 132 overdue, 63 compliances, 11 locations, 7 performers; 48 compliances due two or more times, 45 of them overdue
  two or more times, 40 not completed on any due date; 126 overdue by more than 90 days.
- Also checked: 1105/12022, Apr 2025-Mar 2026, equals the internal side of file 04 (24 compliances, 60 due dates, 48 overdue).
- Against the dashboard (`SP_GetManagementDashboardGraphCounts_Internal`, role MGMT, same user and period): the Internal
  row equals it (119 due, 97 overdue, 9 pending, 2 rejected, 6 timely, 5 delayed). The dashboard leaves Internal Checklist
  out; this report shows it as its own row (36 due, 35 overdue).
- The procedure no longer refuses a user who has internal access but no statutory access. Whether the API lets them start a
  report was not checked.

## Risk, every status per risk level: proof (UAT, 2026-12-17, temporary copy; installed on UAT 11:39 IST and re-checked: 3 of 3 equal)

Decision 2026-12-17 (testers' point 1): Overdue stays as RegTrack counts it; Pending For Review, Rejected and In
Progress are shown next to it, never added to it.
- Six users, three periods each (Apr-Jun 2026, Oct-Dec 2026, FY 2025-26), all nine status groups per risk level and in
  total: 18 of 18 equal to the four Detailed Report runs added up. Every number of file 06 is unchanged, 18 of 18.
- `source-maps/risk.json`: 482 checks, 0 different. Run time is the same as file 06.
- Example 1285/11425, Apr-Jun 2026: 613 due = 436 Overdue + 49 Pending For Review + 23 Rejected + 4 In Progress +
  30 Closed Timely + 42 Closed Delayed + 27 Not Applicable + 2 other.
- The dashboard's "Not Completed" total is its Overdue + Pending For Review + Rejected + In Progress (1285: 513, with its
  own Overdue of 437). Insights does not show that sum.
- Install 15 BEFORE the new worker. An older worker ignores the new columns; a new worker on file 06 leaves the section out.

## Nature, submitted and pending penalties: file 16 (installed on UAT 2026-12-17 12:42 IST and checked there)

Decision 2026-12-17: the penalty must equal the RegTrack dashboard; amounts not submitted yet get their own line.
- Submitted = `PenaltySubmit = 'S'`, `IsPenaltySave = 0`, NonComplianceType 0 or 2 (dashboard rule). Pending = `PenaltySubmit = 'P'`,
  NonComplianceType 0 or 2. Everything else (rejected, no state, NonComplianceType 1) is in no amount; a note gives its count.
- 17 of 17 runs equal to the dashboard's penalty, interest and total, and pending equal to the raw transactions: 1285, 5, 29,
  1283 and 1105 three periods each, 1355 two (Apr-Jun, Jul-Sep 2026). 1355 FY 2025-26 did not finish: the connection dropped.
- The other numbers of file 13 are unchanged: compared before the install for 1285, 5 and 1105. The 29 and 1283 runs overlapped
  the install, so they do not prove this.
- After install 1285/11425 was checked again: Apr-Jun 2026 84,134 (37,580 + 46,554), pending 918,300. File 13 gave 1,002,734.
- The dashboard's row count can be higher (11 against 9): it also counts submitted rows with an amount of 0.
- RegTrack's own pending list for management is always empty: its procedure (`SP_GetPenaltyQuarterWise_Period_V2`) returned
  submitted rows only (it filters on 'S'), so pending cannot be compared on screen there.
- Possible imprisonment counts `Compliance.Imprisonment = 1`. The Detailed Report export shows a tenure only when the years are
  filled in too (1285, Apr-Jun 2026: 13 of 58).

## Internal, performer as in the Detailed Report: file 17 (NOT installed yet; tested on UAT 2026-12-17 as a temporary copy)

Found 2026-12-17 while comparing every report with RegTrack: file 14 took the performer from the compliance's assignment
today, the Detailed Report takes the one saved on each due date (`InternalComplianceScheduledOn.Performerid`), and the
assigned one only when that is empty or not an active user.
- Example 1285/11425, 1 Oct-17 Dec 2026, due dates (overdue): adi Performer 85 (76), Adi Management 9 (8), mgmttest adidemo
  6 (6), aaditech performer 5 (5), Auditor Adi Demo 3 (3). File 14 differed for 17 of the 108 due dates.
- Six users, three periods each: 18 of 18 equal to the Detailed Report per performer, and the names in the repeat list too
  (5 of the 18 have nothing due). File 14 was wrong in 5 of the 18.
- Every other row and total is the same as file 14, 18 of 18. `source-maps/internal.json`: 630 checks, 0 different.
- Install 17 before or after the worker; no column changes. Rollback: run file 14 again.
