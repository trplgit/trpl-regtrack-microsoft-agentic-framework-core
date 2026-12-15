# Detailed Report parity, one dimension at a time (started 2026-12-15)

Reference: `Kendo_DetailedReport_Pagination` (RegTrack's Detailed Report, Standard view).
Files 01-03 installed on UAT 2026-12-15 (18:00 IST) and re-checked there: Risk and Nature equal the standard Detailed Report in 12 of 12 runs (one row per due date). NOT on production. Run the files in number order.

| # | Dimension | File | Change | Rollback |
|---|---|---|---|---|
| 1 | Risk (shared function) | `01_tvfInsightsScopedInstances_v3.sql` | Risk level = `COALESCE(ComplianceInstance.Risk, Compliance.RiskType)`, as RegTrack | `sql/v2/36` |
| 1 | Risk | `02_usp_Insights_Dimension_Risk_v4.sql` | A due date with no known latest status is not counted, as RegTrack | `sql/v2/38` |
| 2 | Nature | `03_usp_Insights_Dimension_Nature_v4.sql` | Same due-date rule; prison-term, Critical and penalty columns count due dates, like their total | `sql/v2/39` |

Also in Risk: "Critical and prison-term are largely the same" is said only when 80% or more of the prison-term
compliances are Critical (SQL + `02_composition_freehand_risk_v6.md`). Nature: `02_composition_freehand_nature_v6.md`.
`src/RegtrackInsights/source-maps/risk.json` goes with files 01-02, `nature.json` with 01 and 03.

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

The Detailed Report has no prison-term or penalty column, so those columns cannot be checked against it.
