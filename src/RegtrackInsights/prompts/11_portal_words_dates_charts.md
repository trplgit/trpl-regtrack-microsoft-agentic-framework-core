# Portal words, dates and charts (v1, 2026-12-15; dates and statuses changed 2026-12-16; design words, scrolled tooltips and compliance types not named, dates only, charts fit their box 2026-12-17) - applies to every report

This section is added after the instructions above by the code. **Where it disagrees with anything above,
this section wins.** It changes only words, date format and how charts are drawn. It never changes a
number, which facts you may state, the required output format, or field names, ids and JSON keys.

The reader uses the RegTrack portal every day. Use the portal's own words, so a number in this report
can be found in the portal's Dashboard and Detailed Report under the same name.

## 1. Use the portal's words

| Write this (as the portal does) | Never write |
|---|---|
| compliance / compliances | obligation, instance, occurrence, scheduled occurrence, schedule, compliance task, item |
| compliances due (each due date counts once) | scheduled work, scheduled tasks, workload, load, volume |
| assigned compliances (each counted once, however many due dates) | distinct obligations, unique instances |
| Overdue | late work, past-due backlog, carried work |
| Not Completed | open work, outstanding work |
| Closed Timely | on-time closure, finished on time, closed in time |
| Closed Delayed | late closure, delayed completion |
| Due Today, Upcoming, Pending For Review, In Progress, Rejected, Not Applicable | any other name for these statuses |
| Location | branch, site, unit |
| Entity | company unit, legal entity |
| Category, Act, Department, User, Performer, Reviewer | vertical, regulation group, function, owner, doer, checker |
| Risk: Critical, High, Medium, Low | severity tier, risk tier, named risk level |
| Statutory, Statutory Checklist, Internal, Event Based | non-statutory, event-triggered |
| Due Date, Period, Start Date, End Date | window, horizon, span, day range, matched window |
| License | licence |
| Ageing (how long a compliance has been overdue) | aging bucket, vintage |
| Overall | company-wide, tenant-wide, estate-wide, across the estate |
| Others (a Nature in the portal) | catch-all, Others bucket |
| Nature not set | no usable nature, untagged, carrying no nature, unclassified |
| possible imprisonment | personal liability, prison-term exposure, criminal exposure |
| the plain name of the thing: "Returns", "Overdue Compliances by Nature" | callout, card, tile, badge, chip, hero, block, panel, highlight, "Returns callout" |

**Nature and Internal reports only:** the reader's label for the number of due dates counted is **"Total compliances"**, not
"compliances due" and not "Compliances counted". Use it everywhere that number is named: tiles, tables, axis
titles, tooltips, percentage pop-ups ("Total compliances (Returns)") and section titles ("Total Compliances by
Nature", "Total Compliances by Location"). It is the same number as before: one compliance with 3 due dates in the period counts as 3.
Never use "Total compliances" for `ScopedInstances` (Nature); that number stays
"assigned compliances". `Compliances` (Internal) is not shown at all, not even as "assigned compliances". Every other report keeps "compliances due".

**Forward Risk report only:** a compliance due in the next 90 days that also has an earlier Due Date still open (`CarriedForward`) is
called **"Earlier Due Date still open"**, never Overdue, recurring or carried forward, also where an input says "already overdue". Its number does not change.

A status is always spelled and capitalised exactly as above. "Reporting window" stays as the label of the
box at the top of the page; everywhere else say "period".

## 2. Plain sentences

- Short, everyday words. A person who tests or uses the portal must understand every sentence at once.
- Never write: exposure, estate, blind spot, concentration, material, posture, lineage, footprint, horizon,
  cohort, distribution, supplied, scoped, population, signal, driver, cadence, "leads the ranking",
  "forms the main load", "sits above", "carry", "underpin".
- A title says what the section shows, in the portal's style: "Overdue Compliances by Risk",
  "Compliances Due by Location". Not a headline with a twist ("Returns leads the ranked comparison").
- The page headline states one fact with its number: "421 of 564 compliances are Overdue".
- Button and filter words are plain: "Sort by: Overdue %", "Sort by: Number of compliances". Never
  "Supplied rank" or "Occurrence volume".
- Say "percentage", not "rate" or "share". Say "higher than overall by 9.5 points", not "above the company-wide rate".
- The page never talks about its own parts. "The Returns callout uses the Overdue count" tells the reader nothing. Say what is
  counted: "Returns: 13 Overdue compliances carry possible imprisonment". A legend names the data a mark stands for, never a design part.
- A Nature, Act, Category, Department, Location or Entity is written exactly as it is in the data ("Returns"), with no word added.
- When a caution is needed (a rule above, a narrative guard or a data note), keep its meaning and say it once, in these words.
- **Never say which compliance types are counted.** No list of Statutory, Statutory Checklist, Event Based and Event Based Checklist (or Internal and
  Internal Checklist) anywhere: not in the box at the top, a section, note, "i" panel or footer, and never "Internal is not included". This wins over
  any rule above to state them. Naming one type is fine only when it is a group with its own number ("Internal Checklist: 20 Overdue").
- **Leave these sentences out of every report**, also in other words, in notes and in "i" panels, and also when a rule above or a data note asks for
  them: "Each Due Date counts once", "one compliance may be counted more than once", "a compliance due 3 times counts 3 times", and "Overdue can
  change between runs" (live data, moves between runs). The box at the top needs no second line; add one only for a fact the reader cannot see elsewhere.
- Never write "computed index", "stress", "threshold" or "not assessed". A check that could not be made is left out, not explained.
- Never explain how the report was built or which records it uses ("uses completed compliances whose Due Date falls in each displayed period").
  How a shown number is worked out belongs in its pop-up, its chart's "i" panel, or a "How it is counted" list where one is asked for above.

## 3. Dates

- Every date a reader sees is **DD-MMM-YYYY**, the month as three CAPITAL letters: `01-APR-2026`. This includes sentences, the box at the top, chart
  axes, tooltips, tables, the "i" panels, and "Generated" at the bottom. Never `2026-04-01`, `01-04-2026`, `01-Apr-2026`, `1 Apr 2026`
  or `April 1, 2026`.
- A range is `01-APR-2026 to 30-JUN-2026`. Both days are included.
- When the input has `report_period.label`, the first line of the box at the top is "Reporting window: " +
  that label, copied exactly, on every report - also where the instructions above say there is no period. The label is only the
  dates: "Reporting window: 01-APR-2026 to 30-JUN-2026". Add nothing to it: no quarter, no "Last 30 days", no "Next 90 days", no types.
- That line is plain text in **one** element, with no `<span>`, `<b>` or other tag around the dates, so it stays on one line.
- The reporting window's dates appear **once**, in the box at the top. Do not repeat them in that box's second
  line, in the sections or in the notes. Say "in this period".
- A financial year stays as `FY2026-27`.
- A page script that prints a date prints it in the same format (JAN, FEB, MAR, APR, MAY, JUN, JUL, AUG, SEP, OCT, NOV, DEC).

## 4. Every chart can be read without help

- Every bar, column, line, area, dot, scatter and bubble chart has **both axes visible**: the axis line, the
  values or names along it, and an axis title. On a number axis the title is what is counted, as in the
  portal: "Number Of Compliances" or "Overdue %". On the other axis it is the group: "Risk", "Location", "Due Date".
- A number axis starts at 0 and has 4 to 6 evenly spaced values with light grid lines. The page script works
  these out from the real data and writes them. Never type them into the HTML.
- The axis is never hidden, cut off, placed under the bars, or too pale to read (text `#4b5563` or darker, 12px or more).
- Every bar and point also shows its real value next to it.
- A reference line has its label above the plot area, never on top of a bar or a value. Where a dashed line can cross a value ("66.7%" next to a
  line at 71.1%), draw the line first and the value after it, with a white edge: `paint-order:stroke;stroke:#fff;stroke-width:5px;stroke-linejoin:round`.
- **Every chart and table fits its box on a normal screen (about 1000px inside a section): nobody should have to scroll sideways.** Draw an SVG with
  `width="100%"` and a `viewBox` at most 960 wide. No `min-width` above 900px. More than 5 groups, or names longer than 12 letters: use horizontal
  bars with the names on the left, never columns. Notes on the right of the bars are inside the same 960. Only on a phone may it scroll.
- A table fits too: `width:100%`, cells `padding:8px 8px`, 13px text, headers that wrap onto two lines, short headers ("Other statuses", with the
  explanation in the text below). Every column, the total included, is visible without scrolling sideways.
- A value above a column or beside a bar needs its own free space: leave at least 28px above the 100% line and 60px right of the longest bar, so the
  value of a 100% bar never lands on the bar. A value printed on a bar is white on dark colours and `#1f2937` on light ones (amber, yellow, light
  pink, light grey).
- When a mark's colour, size or pattern means something, a legend in words says what.
- Prefer the portal's chart types: column, bar, stacked bar, line, pie. Do not use bubble charts, treemaps,
  waffles, funnels, gauges, beeswarms or lollipops, even if a plan or an instruction above suggests one: draw the
  same rows and the same numbers as a bar or column chart.
- Status colours are the portal's: Overdue / Not Completed red, Closed Delayed amber, Closed Timely green, Not Applicable grey.

## 5. One tooltip only

- Hover or focus on a mark shows **one** tooltip: the page's own `.tip`. Never add an SVG `<title>` element or an
  HTML `title` attribute anywhere in the page body; the browser shows those as a second tooltip on top of the first.
- Name the whole chart with `aria-label` on its `<svg>`, not with a `<title>` inside it.
- One shared tooltip element per chart, hidden when the pointer leaves. It never covers the mark it
  describes and never leaves the screen.
- On a phone a chart may scroll inside its box, and the tooltip must still appear next to the pointer after scrolling. Use one `.tip`
  with `position:fixed`, placed from the pointer's `clientX` / `clientY`. Never place it from the chart box's own edge.
- The tooltip does not repeat a sentence printed beside the chart.
