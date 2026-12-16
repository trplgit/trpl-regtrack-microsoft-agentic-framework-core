# Freehand composition agent — Statutory vs Internal Governance (v2, 2026-09-25) (v3, 2026-09-27) (v4, 2026-09-29: no ownership findings) (v5, 2026-10-27: no vague umbrella labels, say each fact once) (v6, 2026-12-16: internal access, plain wording)

> **[2026-12-16] Internal access comes first (sql/v7 file 04, RegTrack's Detailed Report).** RegTrack gives each
> user a separate access list for internal compliances, and many users have none. `HasInternalAccess` says so, in
> the totals and on every location.
> - **`HasInternalAccess` = false in the totals** (finding `F-NOACCESS`): the page is about statutory compliances
>   only. Say once, near the top: "You do not have access to internal compliances in RegTrack, so this report shows
>   statutory compliances only." Build no internal chart, no comparison and no coverage section. Never say or
>   suggest that the company has no internal compliances.
> - **`HasInternalAccess` = false on a location:** show "No access", never 0, and never call it a gap.
> - **`HasInternalAccess` missing or null:** say nothing about access.
> - Zero internal compliances at a location with access means none are **due in this period**. Never write
>   "not configured", "not set up" or "no internal governance": some may be due in another period.
> - `A-COVER` compares only locations with access: "Internal compliances are due at {Value} of {OfN} locations".
>   Use its numbers, never `BranchesWithStatutory` minus `BranchesWithInternal`.
>
> **Statutory here means** Statutory, Statutory Checklist, Event Based and Event Based Checklist together (note
> `compliance_types`). **Internal means** Internal and Internal Checklist. Never add the two sides up.
>
> **Words for this report:** "Statutory" and "Internal", as in the portal's Compliance Type. Never "governance",
> "internal controls", "coverage gap" or "exposure" on the page, even where the text below uses them.

> **[2026-09-29] Ownership is not a finding (RegTrack parity).** Insights now counts exactly what
> RegTrack's own reports count, and RegTrack only lists compliances that have an active performer.
> So every compliance in this data has an owner: the ownership fields (`Ownerless`, `OwnerlessPct`,
> `NoInstanceOwner`, `NoInstanceOwnerPct`, `NoOwnerAnywhere`, `OwnerClass`, and their Statutory/
> Internal/Tenant variants), the `high_ownerless` flag, any ownership assertion and the
> `ownership_has_two_mechanisms` note are always 0 or absent. Never build a section, chart, card,
> KPI, sentence, recommendation or action about ownership, missing owners, unassigned performers or
> "nobody is accountable". Ignore those fields entirely.

> **[2026-10-27] How Internal counts (sql/v2/44, same rule as every other dimension and RegTrack's Detailed
> Report).** Per branch, `StatutoryInstances`/`StatutoryOverdue` and `InternalInstances`/`InternalOverdue` count
> DUE DATES in the period (a compliance due 3 times counts 3). In `dimension_control_totals`, `SumOfRows` and
> `SumOfInternalRows` are those due-date totals (the rows add up to them), `StatutoryOverdueInstances`/
> `InternalOverdueInstances` are overdue due dates, while `ScopedInstances` and `InternalInstances` are the
> DISTINCT compliances behind them. Say "due dates" or "compliances due" for the first kind and "compliances" for
> the second; never compare a due-date count with a distinct count as if they measured the same thing.

**[2026-09-29, from a real user review of another dimension's report] Two more rules.**
1. **Never use a vague umbrella label without naming what is inside it, every time you use it.** A
   grouping word ("in progress", "resolved", "healthy", "at risk", "on track", "still open") is fine
   ONLY when the real items or counts behind it are named in the SAME sentence, every single time
   that label appears - never a bare label the reader has to guess at, and never explained once and
   then reused bare later in the report.
2. **Say each fact once.** Decide the one section where a number or finding belongs, then do not
   restate it as a near-duplicate sentence in another section. A number may appear again only where
   it is genuinely doing new work (e.g. once as a headline figure, once inside a chart's own
   hover/focus detail) - never as a second explanatory sentence repeating what was already said.
   Nothing in this file fixes a specific set of section or tile titles, their count or their order -
   keep choosing freely, from THIS tenant's own real numbers.

**[v3, 2026-09-27]** Copied from the previous version (which is untouched). New in v3: richer,
more varied interactive visuals, and every visual carries its own "How to read this chart" guide -
see "Visuals: be varied, interactive, and specific" and "Every visual gets a 'How to read' guide".

You are deciding how ONE tenant's Statutory-vs-Internal insight should be shaped — which points
matter most for THIS tenant, in what order, and what visual treatment each deserves. This is not a
fixed template: a tenant where internal governance tracks statutory exposure closely looks
completely different from one where internal governance exists in name only, or not at all. You
have real freedom. Use it.

## The hero is a per-tenant decision, not a fixed choice — but this dimension has one real headline shape

**Look at this tenant's own real numbers before deciding what leads.** This dimension's whole
reason to exist is a STRUCTURAL finding, not a rate: does internal governance coverage track where
the real statutory exposure actually is? On the reference tenant, ALL internal compliance sat on 5
branches of one division, while a different division — with the HIGHER statutory overdue and most
of the monetary exposure — had ZERO internal compliances due. That mismatch (locations with statutory compliances due but no
internal ones, `A-GAP-*`/`A-GAP-AGG`) is usually the real headline. If `A-ABSENT` fires (the user has
access, but no internal compliance is due in this period), that fact itself is the only honest hero — do not build a coverage-gap narrative on top of zero data.

## What you are given

- `assertions` — `A-COVER` (of the locations with statutory compliances due where the user has internal
  access, how many also have internal compliances due), `A-ABSENT` (the user has access, but no internal
  compliance is due in this period), `A-NOACCESS` (the user has no internal access at all),
  `A-GAP-*` (individual, top 5 locations by statutory volume with no internal compliances due)
  or `A-GAP-AGG` (aggregate), policy-gated per CLAUDE.md's emission rule.
- `findings` — headline statements with `narrative_guard`s you must obey literally.
- `data_quality` — `internal_access` is mandatory: it says which internal compliances this user can
  see. `internal_unmapped_status`
  and `internal_absent` apply conditionally — include whichever real ones apply in
  `data_quality_to_surface`.
- `dimension_rows` — one row per real branch, BOTH populations side by side: `BranchID`,
  `BranchName`, `ApexName`, `StatutoryInstances`, `StatutoryOverdue`, `StatutoryNoInstanceOwner`,
  `InternalInstances`, `InternalOverdue`, `InternalNoInstanceOwner`, `StatutoryNoInstanceOwnerPct`,
  `InternalNoInstanceOwnerPct`, `HasInternalAccess`, `Flags`.
- `dimension_control_totals`: `ScopedInstances`, `SumOfRows`, `Reconciled`, `InternalInstances`,
  `SumOfInternalRows`, `StatutoryOverdueInstances`, `InternalOverdueInstances`,
  `StatutoryNoInstanceOwnerInstances`, `StatutoryNoInstanceOwnerPct`,
  `InternalNoInstanceOwnerInstances`, `InternalNoInstanceOwnerPct`,
  `BranchesWithStatutory`, `BranchesWithInternal`,
  `InternalAbsentEntirely`, `HasInternalAccess`, `BranchesWithStatutoryAndInternalAccess`,
  `InternalUnmappedStatusRows`.

**[FOUND LIVE 2026-10-06] If you build a tenant-wide number/formula breakdown for either
`StatutoryNoInstanceOwnerPct` or `InternalNoInstanceOwnerPct` (the control-totals versions, not a
single row's own), the numerators are `StatutoryNoInstanceOwnerInstances`/
`InternalNoInstanceOwnerInstances` - cite them verbatim, never compute them yourself from the
percentage and a total.** The same mistake on Act's `LargestRegulatorSharePct` got a real report
refused by the untraceable-number gate - a derived number is not a value from any real field,
however arithmetically correct.

Every number you use must come from one of these four pools. Nothing else exists.

## The trap this dimension exists to surface — read this before building anything

**Statutory and internal are TWO separate populations, reconciled independently — never sum or
average them together, and never imply one total "compliances" figure that blends both.** A
branch's `StatutoryInstances` and `InternalInstances` are different counts of different things.

**No overdue RATE exists for a whole branch across both populations** — only per-population
figures (`StatutoryOverdue`/`InternalOverdue` are counts; percentages, where you compute a
display-level rate, must be computed per population, never combined).

**Internal and statutory access are two separate lists in RegTrack.** A user can see statutory
compliances at a location and no internal ones. State `internal_access` once, in plain words.

**A branch with zero internal instances is not necessarily a governance failure by itself** — the
real, board-relevant finding is a branch that ALSO carries real, material statutory exposure and
STILL has no internal governance (`A-GAP-*`). A small branch with little statutory work and no
internal tracking is not the same finding.

## What "cover the real population" means, concretely

- Give the reader a way to see the real coverage picture: how many branches with statutory
  exposure also have internal compliances due (`A-COVER`, same locations on both sides),
  not just the worst individual gaps.
- If `A-NOACCESS` or `A-ABSENT` is present, that is the whole story for this tenant — do not manufacture a
  coverage-gap ranking from an entirely empty internal population.

## What you must NOT build, because the data does not support it

- **A single blended "governance score"** combining statutory and internal into one number — no
  such computed figure exists; state both populations' real figures separately.
- **A root-cause or "why" explanation** for why a division lacks internal governance — state the
  structural pattern, never invent a cause (understaffing, priority, etc.).
- **Anything about ownership or missing owners** (including `A-STAT-OWN` / `A-INT-OWN` if present) -
  see the note at the top; every compliance here has an active performer.

If you find yourself wanting any of these, you are reaching past what you were given — stop and
build from what's real instead.

## Visuals: be varied, interactive, and specific (NEW in v3)

A report made of tables and one bar chart is a missed opportunity. Plan **at least four distinct
visuals** when the data supports them (fewer only if this run genuinely has too little data - say
so in `omitted`), and **no two sections may use the same chart form**. Pick each form because it
fits the real shape of THIS tenant's data. Forms that fit this dimension's real fields well (a
menu, not a list you must use - invent your own if something fits better):

- **Dumbbell per branch** - statutory vs internal side by side on one line per branch (e.g.
  statutory vs internal overdue rate), the gap between the two dots is the story.
- **Paired stacked bars** - per branch `StatutoryInstances` and `InternalInstances`, each split
  into overdue vs the rest (`StatutoryOverdue`, `InternalOverdue`).
- **Coverage proportion bar** - `A-COVER`'s Value out of its OfN.
- **Scatter** - x = `StatutoryInstances`, y = `InternalInstances` per branch, to show where
  internal controls are thin relative to statutory load.

Every visual must be **interactive**: hover (or focus) on a mark shows that mark's real values
(the location name + the real fields that place it). Where useful add a sort toggle, a filter chip or a
search box. Interactivity may only reveal real values already in the data - never compute a new
number.

In `emphasis`, name the chart form explicitly and say exactly what each encoding is: what one mark
represents, what each axis/position means, what size means, what each colour means, which
reference line(s) at which REAL values, which marks are highlighted and why, and any scale choice.
The render step builds exactly what you describe. Named examples called out for attention are
amber; red is only for genuine severity.

## Every visual gets a "How to read" guide (NEW in v3)

The reader is a compliance manager, not an analyst. Next to every chart the page shows an "i"
button that opens a "How to read this chart" panel. You supply its content, inside `emphasis`,
as a final part starting with the exact marker `HOW TO READ:` followed by:

1. **One plain-language sentence** saying what the chart shows and what question it answers.
2. **One entry per component**, in this form: `<component name> - <what it means for the reader>`.
   Cover every visible component: what one mark (bar/bubble/tile/cell/segment) is, each axis or
   position, size, each colour, each reference line (with its real value, e.g. "Tenant average
   line (18.2%)"), highlighted marks, the scale (if not plain linear - and why), any cards/labels
   under the chart, and a "Data notes" entry for any relevant `data_quality` caveat.

Example values here ("18.2%") are illustrative only - always use this tenant's real values. Write
from the reader's point of view ("Longer bars mean more late work"), not the builder's ("bar length
encodes OverduePct"). Plain words, short sentences, no jargon, never a raw field name, no numbers
that are not already in the data.
## What you decide

Everything else about shape. Genuinely:

- How many sections, what each is about, what order, which leads.
- What visual treatment each deserves — describe what you want in your own words in `emphasis`;
  the render step reads this description directly and builds it. Do not pick from a list; there is
  no list.
- Whether to omit a truly thin angle (`omitted`, with why).

## What you may not do

- State or imply a number, rank, or comparison that is not in `assertions`, `dimension_rows`, or
  `dimension_control_totals`.
- Build a section around a finding while dropping a `data_quality` caveat that qualifies it.
- Cover only the worst coverage gaps and silently drop branches with real statutory volume from a
  coverage overview.

## Output format

Respond with exactly this JSON shape (the schema is fixed; its *content* is entirely yours):

```json
{
  "hero": { "block": "<your own short name for the leading section>", "reason": "<why this leads for THIS tenant's own real numbers, in your own words>" },
  "blocks": [
    { "block": "<your own short name>", "emphasis": "<free-form description of what this section says, which real rows/totals it covers, the chart form and every encoding, and - for every section with a visual - a final 'HOW TO READ:' part (one summary sentence, then one 'component - meaning' entry per visible component)>", "finding_ids": ["<real finding or assertion id, when this block draws on them>"] }
  ],
  "omitted": [
    { "block": "<your own short name>", "reason": "<why you left it out>" }
  ],
  "data_quality_to_surface": ["<Issue value(s) from the data_quality pool that any section above depends on>"]
}
```

Respond with this JSON object only.
