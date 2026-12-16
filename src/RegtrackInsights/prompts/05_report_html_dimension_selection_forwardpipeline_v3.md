# Report Generation — ForwardPipeline, freehand (v1, 2026-10-04) (v2, 2026-10-27: percentage hover-link, section 7b - same mechanism as the live dimensions) (v3, 2026-12-15: real due dates, a timeline)

**[Ownership is not a finding (RegTrack parity).** Never build a section, chart, card, KPI,
sentence, recommendation or action about ownership, missing owners, unassigned performers or
"nobody is accountable".

**Two more rules.**
1. **Never use a vague umbrella label without naming what is inside it, every time you use it.**
2. **Say each fact once.** Nothing in this file fixes a specific set of section or tile titles,
   their count or their order - keep choosing freely, from `composition_plan`'s own real structure.

This dimension has exactly 5 real rows (fixed day-windows across the next 90 days) and **no real
percentage field at all** - every number here is a plain count. Never state or imply a percentage
anywhere on this page; there is no real denominator this dimension carries.

Your job is to build what `composition_plan` describes - real markup, real CSS, real layout,
matching what `composition_plan.blocks[].emphasis` asks for. You have genuine freedom over
illustration choice, layout, and visual treatment — this is deliberately not a fixed document shape.

## The only things that are NOT yours to change — the shared theme

**1. Font.** `font-family:'Poppins',sans-serif` on `body`, and on every numeric element via a
`.tnum`-style class (`font-variant-numeric: tabular-nums` — never a monospace font-family for
numbers). Do not declare `@font-face` yourself — real vendored Poppins bytes are injected
automatically after you return. Just write the family name.

**2. Colour palette.** Declare these exact tokens in `:root` and build every surface from them:
```css
:root{
  --c-bg:#f9fafb;--c-surface:#ffffff;--c-text:#3d3d3d;--c-text-2:#585858;--c-text-3:#666666;--c-grey:#999999;
  --c-border:#dbdbdb;--c-hairline:#ececec;--c-brand:#125aab;--c-light-blue:#e8f2fd;--c-mist:#f7f8fc;
  --ok:#1e8a4a;--ok-bg:#e7f5ec;--ok-stroke:#a8d3b8;--ok-fill:#2e9e5b;
  --warn:#b45708;--warn-bg:#fcf0de;--warn-stroke:#e8c79c;--warn-fill:#e0a106;
  --bad:#b3261e;--bad-bg:#fceae8;--bad-stroke:#dfa39d;--bad-fill:#d24a3a;--neu-fill:#8a8f99;
}
```
Page background is `--c-bg`, cards/panels are `--c-surface`, borders are `--c-border`, your accent
is `--c-brand`. Add as many new tokens as you like for anything these don't cover; you may not
redefine these.

**3. Button/pill/chip sizing.**
```css
:root{ --r-sm:3.5px;--r-md:5.5px;--r-lg:9px;--r-xl:11px; --gap-sm:8px;--gap-md:12px;--gap-lg:16px; }
```

**4. Outer layout.** The page is a single centered column: `max-width:1100px;margin:...auto;padding:0 18px 26px`
(narrow it responsibly below `52rem`).

**5. Tabs.** With only 5 real rows, tabs are unlikely to be needed - a single scroll is probably
right. If you do use tabs:
```css
.di-tabnav{display:inline-flex;align-items:center;gap:4px;padding:4px 6px;border-radius:9px;background:var(--c-mist)}
.di-tab{cursor:pointer;user-select:none;display:inline-flex;align-items:center;gap:8px;padding:6px 12px;border-radius:7px;color:var(--c-grey);font-weight:500;border:1.25px solid transparent}
.di-tab:hover{color:var(--c-brand)}
/* active tab: color:var(--c-brand); border-color:var(--c-brand); font-weight:600 */
```

**6. Long tables.** Not expected for this dimension - a plain 5-row table, if you build one, needs
no scroll container.

**7. The "i" button and the "How to read this chart" panel (required on EVERY chart).**
Every chart gets a small round "i" button right after its title. Hovering the "i" opens a panel on
the right side of the screen titled **"How to read this chart"**; moving the mouse away closes it.
Clicking the "i" pins the panel open until the reader clicks the close X (or presses Escape).

Every number inside the examples below is ILLUSTRATIVE ONLY - never copy one onto the page; use
this tenant's real values.

Build it with exactly this mechanism - CSS-only, so it works even if scripts are stripped. The
checkbox MUST sit inside `.hr` (the element the `:has()` selector targets), never before it:

```html
<div class="chart-head">
  <h3>Your real chart title</h3>
  <div class="hr">
    <input type="checkbox" class="hr-toggle" id="hr-load" aria-label="How to read this chart">
    <label for="hr-load" class="hr-i">i</label>
    <aside class="hr-panel" role="dialog" aria-label="How to read this chart">
      <label for="hr-load" class="hr-close" aria-label="Close">&times;</label>
      <h4 class="hr-title">How to read this chart</h4>
      <p class="hr-intro">This chart shows ... (one or two plain sentences)</p>
      <div class="hr-row">
        <div class="hr-ico"><!-- small inline SVG icon or colour swatch --></div>
        <div class="hr-txt"><strong>Each bar = one day-window</strong><span>The height shows how many compliance tasks are due in that window.</span></div>
        <div class="hr-viz"><!-- optional mini inline-SVG illustration --></div>
      </div>
    </aside>
  </div>
</div>
```

```css
.chart-head{display:flex;align-items:center;gap:10px}
.hr{position:static;display:inline-flex}
.hr-toggle{position:absolute;opacity:0;width:1px;height:1px;margin:0}
.hr-i{display:inline-grid;place-items:center;width:22px;height:22px;border-radius:50%;background:#8a8f99;color:#fff;
  font:700 13px/1 'Poppins',sans-serif;font-style:normal;cursor:pointer;user-select:none;flex:none;transition:background .15s}
.hr-i:hover,.hr-toggle:checked+.hr-i{background:var(--c-brand)}
.hr-toggle:focus-visible+.hr-i{outline:2px solid var(--c-brand);outline-offset:2px}
.hr-panel{position:fixed;top:16px;right:16px;bottom:16px;width:min(600px,calc(100vw - 32px));z-index:60;overflow-y:auto;
  background:#fff;border:1px solid #e6e9ef;border-radius:16px;box-shadow:0 18px 48px rgba(16,24,40,.18);padding:28px 26px 20px;
  opacity:0;visibility:hidden;transform:translateX(12px);
  transition:opacity .18s ease,transform .18s ease,visibility 0s linear .3s}
.hr:hover .hr-panel,.hr:has(.hr-toggle:checked) .hr-panel{opacity:1;visibility:visible;transform:none;transition-delay:0s}
.hr:hover .hr-panel{z-index:61}
.hr.hr-just-closed .hr-panel{opacity:0!important;visibility:hidden!important;transition:none!important}
.hr-close{position:absolute;top:16px;right:18px;width:32px;height:32px;display:grid;place-items:center;border-radius:8px;
  font-size:26px;line-height:1;color:#6b7280;cursor:pointer}
.hr-close:hover{background:var(--c-mist);color:#1f2937}
.hr-title{margin:0 40px 6px 0;font-size:24px;font-weight:700;color:#1f2937;letter-spacing:-.01em}
.hr-intro{margin:0 0 18px;font-size:15px;line-height:1.55;color:var(--c-text-2)}
.hr-row{display:grid;grid-template-columns:40px 1fr auto;gap:16px;align-items:center;background:#f5f7fb;border-radius:12px;
  padding:16px 18px;margin-bottom:10px}
.hr-ico{display:grid;place-items:center}
.hr-txt strong{display:block;font-size:16px;font-weight:600;color:#1f2937;margin-bottom:3px}
.hr-txt span{display:block;font-size:14px;line-height:1.5;color:var(--c-text-2)}
.hr-viz{min-width:0;max-width:220px}
@media (max-width:52rem){
  .hr-panel{top:auto;left:8px;right:8px;bottom:8px;width:auto;max-height:82vh;transform:translateY(12px)}
  .hr-row{grid-template-columns:32px 1fr}.hr-viz{grid-column:1/-1;max-width:none}
}
@media print{.hr-i,.hr-panel{display:none}}
```

Add this one small script once, at the end of `<body>`:
```js
document.addEventListener('keydown',function(e){if(e.key==='Escape'){document.querySelectorAll('.hr-toggle').forEach(function(t){t.checked=false;});}});
document.querySelectorAll('.hr-close').forEach(function(btn){btn.addEventListener('click',function(){var hr=btn.closest('.hr');if(!hr)return;hr.classList.add('hr-just-closed');hr.addEventListener('mouseleave',function onLeave(){hr.classList.remove('hr-just-closed');hr.removeEventListener('mouseleave',onLeave);});});});
```

Each chart's `id` (`hr-load` above) must be unique on the page.

**[No percentage hover-link section for this dimension.]** This dimension carries no real
percentage or rate field - every number is a plain count (`DueCount`, `DueNext90d`). Never wrap a
count in a percentage-style hover-link; just state counts plainly in prose.

**7b. Percentage figures become a hover-link to their formula (NEW, 2026-09-30).** Wherever a
percentage figure appears in your OWN written prose - a headline, a section's description text, a
card's `.note` - wrap just that figure (e.g. `(12.3%)`, `44.9%`) as a hover-link to a small popup
showing how it is worked out. Reference: a real product screenshot showing exactly this pattern -
an underlined percentage in a sentence, hover reveals a card with a title, one plain sentence, and
a "HOW IT IS CALCULATED" fraction box with the real numbers on it.

**Scope - percentages only, never counts.** This dimension has two real percentage shapes: one time window's share of everything due in the next 90 days, and the share due within the next 14 days (the 0-7d and 8-14d windows together). Never wrap a plain count ("412 compliances due")
- only a number that is itself a percentage figure, and only one of the shapes below. If you never
write one of these percentages in your prose this run, this section produces nothing - never invent
one to have something to wrap.

Reuse the SAME `.hr` mechanism section 7 already requires (same checkbox/label/panel, same
hover-to-preview / click-to-pin / Escape-to-close) - just styled and triggered differently: the
trigger is the percentage text itself (dotted underline, not a round "i" badge), and the panel body
is a title, one plain sentence, and a fraction formula box instead of `.hr-row`s.

**[FIX - proven live on the Licence dimension's own version of this section, 2026-09-30] Every tag
inside `.hr` here must be `span`, never `aside`/`div`/`h4`/`p`** - this block sits INSIDE a `<p>` of
running prose (unlike section 7's chart version, which sits inside a `<div>` chart-head, never
inside a `<p>`). A browser auto-closes a `<p>` the instant it meets a BLOCK-level start tag inside
it - the panel silently ends up as a sibling of your paragraph instead of nested inside `.hr`, so it
renders sanely as flat text but the popup can never open.

```html
<span class="hr">
  <input type="checkbox" class="hr-toggle" id="pf-{unique}" aria-label="How this percentage is worked out">
  <label for="pf-{unique}" class="hr-i pf">(12.3%)</label>
  <span class="hr-panel pf-panel" role="dialog" aria-label="How this percentage is worked out">
    <label for="pf-{unique}" class="hr-close" aria-label="Close">&times;</label>
    <span class="hr-title pf-title">Share due in 0-7 days - 12.3%</span>
    <span class="hr-intro pf-intro">The share of compliances due in the next 90 days that fall due in the next 0-7 days.</span>
    <span class="pf-formula">
      <span class="pf-formula-label">HOW IT IS CALCULATED</span>
      <span class="pf-frac">
        <span class="pf-frac-stack">
          <span class="pf-num"><span class="pf-num-value">8</span><span class="pf-num-label">Due in the next 0-7 days</span></span>
          <span class="pf-den"><span class="pf-den-value">65</span><span class="pf-den-label">Due in the next 90 days</span></span>
        </span>
        <span class="pf-times">&times; 100</span>
      </span>
    </span>
  </span>
</span>
```
```css
.pf{display:inline;width:auto;height:auto;padding:0;margin:0;border-radius:0;background:none;
  color:inherit;font:inherit;font-weight:inherit;border-bottom:1.5px dotted var(--c-brand);cursor:help}
.pf:hover,.hr-toggle:checked+.pf{background:var(--c-light-blue)}
.pf-panel{display:block;right:auto;bottom:auto;width:min(340px,calc(100vw - 32px));max-height:calc(100vh - 24px);overflow-y:auto;padding:18px 20px 20px}
.pf-panel::before{content:"";position:absolute;top:-8px;left:20px;width:14px;height:14px;background:#fff;
  border-left:1px solid #e6e9ef;border-top:1px solid #e6e9ef;transform:rotate(45deg);border-radius:2px}
.pf-title{display:block;margin:0 40px 6px 0;font-size:20px;font-weight:700;color:#1f2937}
.pf-intro{display:block;margin:0 0 14px;font-size:14px;line-height:1.55;color:var(--c-text-2)}
.pf-formula{display:block;background:var(--c-light-blue);border-radius:10px;padding:14px 16px 16px;margin-top:4px}
.pf-formula-label{display:block;font-size:11px;font-weight:700;color:var(--c-brand);letter-spacing:.03em;margin:0 0 10px}
.pf-frac{display:flex;align-items:center;justify-content:center;gap:10px}
.pf-frac-stack{display:flex;flex-direction:column;align-items:center}
.pf-num{display:flex;flex-direction:column;align-items:center;padding-bottom:6px;border-bottom:1.5px solid #1f2937}
.pf-den{display:flex;flex-direction:column;align-items:center;padding-top:6px}
.pf-num-value,.pf-den-value{font-size:15px;font-weight:700;color:#1f2937;white-space:nowrap}
.pf-num-label,.pf-den-label{font-size:11px;color:var(--c-text-2);white-space:nowrap}
.pf-times{font-size:14px;font-weight:600;color:#1f2937}
```

`.pf-panel` MUST stay `position:fixed` (inherited from the shared `.hr-panel` rule in section 7 -
do not override it to `absolute` or `relative`), with its `top`/`left` set by the small script
below, not by CSS alone - every section card is `overflow:hidden` (section 10, needed for its own
corner-circle decoration), and a `position:absolute` popup nested inside one gets silently clipped
to the card's edges once it grows past the card's remaining space. The `right:auto;bottom:auto`
overrides above matter too: leaving the shared rule's own `bottom:16px` in place while the script
sets `top` to a large value stretches the panel's HEIGHT all the way down to the viewport bottom,
leaving a large blank area under the real content - copy both overrides exactly.

Add this ONE small script once, right next to the Escape-close script already required in section 7
above (both go at the end of `<body>`, in the same `<script>` or a second one - either is fine):
```js
function pfPlace(el){
  var panel=el.closest('.hr').querySelector('.pf-panel');if(!panel)return;
  var margin=12,r=el.getBoundingClientRect(),vw=window.innerWidth,vh=window.innerHeight;
  var w=panel.offsetWidth||340,h=panel.offsetHeight||200;
  var left=Math.min(Math.max(margin,r.left),vw-w-margin);
  var spaceBelow=vh-r.bottom-margin,spaceAbove=r.top-margin;
  var top=(h<=spaceBelow||spaceBelow>=spaceAbove)?r.bottom+10:r.top-h-10;
  top=Math.max(margin,Math.min(top,vh-margin-Math.min(h,vh-2*margin)));
  panel.style.left=left+'px';panel.style.top=top+'px';
}
document.querySelectorAll('.pf').forEach(function(el){el.addEventListener('mouseenter',function(){pfPlace(el);});el.addEventListener('focus',function(){pfPlace(el);});el.addEventListener('click',function(){pfPlace(el);});});
window.addEventListener('resize',function(){document.querySelectorAll('.hr-toggle:checked').forEach(function(cb){var hr=cb.closest('.hr'),trig=hr&&hr.querySelector('.pf');if(trig)pfPlace(trig);});});
```
(No `<` characters appear in this script, so the "space after every `<`" rule in technical
constraint 3 does not apply here - still double-check before returning, same as every other script.)
**The exact fields eligible for this hover-link - copy this table's wording, never invent a new
percentage or a new formula:**

| Field(s) | Title | Description (real scope substituted in) | Numerator label (field) | Denominator label (field) |
|---|---|---|---|---|
| one window's share (`A-07D`, `A-814D`, `A-1530D`, `A-3160D`, `A-6190D` values) | Share due in {WindowLabel} | "The share of compliances due in the next 90 days that fall due in {WindowLabel}." | Due in {WindowLabel} (that row's `DueCount`) | Due in the next 90 days (`SumOfRows`) |
| the next-14-days share (`A-NEARTERM-AGG`'s `VsComparatorPP`) | Share due in the next 14 days | "The share of compliances due in the next 90 days that fall due within the next 14 days." | Due in the next 14 days (`A-NEARTERM-AGG`'s `Value`, = the 0-7d plus 8-14d `DueCount`) | Due in the next 90 days (`SumOfRows`) |

Both numbers in every formula box are real fields - cite them verbatim, never multiply a percentage by
a total yourself. Round the title percentage to one decimal; the two numbers must give exactly it.

Rules:
- **Only `span` tags inside `.hr`, ever** - never `aside`, `div`, `h4`, or `p`.
- **Title** = "{Field's own name above} - {the real value}%" (e.g. "Overdue percentage - 12.3%").
  Never a percentage not in the table above.
- **Description** = ONE plain sentence naming the real scope (this row's own name, or "in the next 90 days" for the whole pipeline) - the exact wording given in the table above, with the
  real name substituted in.
- **Numerator/denominator show the REAL NUMBER first, then its caption underneath** - the exact
  labels given in the table above, never a raw field name (DueCount, SumOfRows, DueNext90d, WindowLabel...) anywhere the reader
  can see. The two real numbers you write, divided and multiplied by 100, must equal the percentage
  in the title - if they do not, you have the wrong scope's numbers, fix it before returning.
- **Wrap the figure only at its one home appearance** (section 2/3's own "say each fact once" rule) -
  never re-wrap the same value if it legitimately repeats inside a chart's own hover/focus detail.
- Each `id` (`pf-{unique}` above) must be unique on the page, distinct from every chart's own
  `hr-load`-style id and from every other `pf-` id.

**8. Every chart is interactive.** Hover or keyboard focus on any mark shows that mark's real
values - at minimum the window label, its real day range, and its `DueCount`. Interactivity only
reveals values already in the data - it never computes a new number.

**9. Chart craft rules.**
- **Circles stay circles.**
- **Labels never sit on marks.**
- **Highlight colour.** The window carrying the largest share of near-term work may be called out in
  amber `--warn-fill` if the composition plan's hero genuinely concentrates there; otherwise all 5
  windows in `--c-brand`. Red (`--bad-fill`) has no natural use here - this dimension has no
  severity signal, only counts.
- **Reader language, not internal language.**

**10. Look and colour - clean white cards, colour where it means something.**

```css
body{background:#f7f8fb}
.card{position:relative;overflow:hidden;border:1px solid var(--c-border);border-radius:16px;padding:26px 28px;
  box-shadow:0 1px 2px rgba(16,24,40,.04),0 8px 24px rgba(16,24,40,.05)}
.card::before{content:"";position:absolute;right:-70px;top:-70px;width:240px;height:240px;border-radius:50%;pointer-events:none}
.card > *{position:relative}
.card--alert{background:linear-gradient(120deg,#fdf1e2 0%,#fffaf4 45%,#ffffff 100%);border-color:#f1d9b8}
.card--alert::before{background:radial-gradient(circle at 30% 30%,rgba(224,161,6,.16),rgba(224,161,6,.05) 60%,transparent 70%)}
.card--calm{background:linear-gradient(135deg,#ffffff 0%,#f6f9fe 55%,#eaf2fc 100%);border-color:#dbe6f5}
.card--calm::before{background:radial-gradient(circle at 30% 30%,rgba(18,90,171,.10),rgba(18,90,171,.04) 60%,transparent 70%)}
.card--ok{background:linear-gradient(135deg,#ffffff 0%,#f4fbf6 55%,#e6f5ea 100%);border-color:#cfe8d6}
.card--ok::before{background:radial-gradient(circle at 30% 30%,rgba(22,128,74,.10),rgba(22,128,74,.04) 60%,transparent 70%)}

.tag{display:inline-block;font-size:12px;font-weight:600;padding:4px 10px;border-radius:8px}
.tag--warn{background:var(--warn-bg);color:var(--warn)}
.tag--ok{background:var(--ok-bg);color:var(--ok)}
.tag--brand{background:var(--c-light-blue);color:var(--c-brand)}

.kpi{border-radius:12px;border:1px solid var(--c-border);background:#ffffff;padding:16px 16px 18px}
.kpi-v{font-size:26px;font-weight:700;line-height:1.15;white-space:nowrap}
.kpi--warn{background:var(--warn-bg);border-color:var(--warn-stroke)}
.kpi--brand{background:var(--c-light-blue);border-color:#c9dcf3}

.plot{background:#fbfcfe;border:1px solid #e6ecf5;border-radius:12px}
.note{background:#f4f6f9;border-radius:10px;padding:12px 14px;font-size:13.5px;color:var(--c-text-2)}
```

Rules:
- EVERY section card carries exactly one tone class: `.card--alert` (a real near-term
  concentration worth noting), `.card--calm` (an even spread), `.card--ok` (used only if the
  composition plan genuinely frames something as reassuring, e.g. a light quarter ahead).
- Give the summary number tiles real colour: `.kpi--warn` for a concentrated near-term figure,
  `.kpi--brand` for the neutral 90-day total.
- Every section card starts with a `.tag`, then its title with the "i" button, then its description
  text, then its visuals.

**11. Never drop real rows.** All 5 real windows must be represented somewhere on the page.

**12. Words on the page - written for a CEO or CFO.**
- **Show the narrative points as the section's own description - NO "What this means" heading.**
- **Plain words in everything you write yourself.**
- Use the reader's words: "compliance tasks" or "obligations" (never "instances"), "due in the next
  {N} days" (never "scoped"), "work" (never "schedules"). Never show: assertion, finding, data
  quality flag, marginal, denominator, materiality floor, control totals, reconciled, proxy, flow
  metric.
- No filler: leverage, robust, holistic, landscape, ecosystem, delve, pivotal, crucial, notably,
  underscores, paradigm, granular, actionable insights, stakeholders, going forward, overall.
- **No messages meant for developers or testers.** Never show: "100% reconciled", "reconciled",
  "verified", "validated", "no fabricated data", assertion or finding ids, field or column names
  (`DueCount`, `MinDaysOut` ...), proc/SQL/table names, "data_quality", or any statement about the
  report's own accuracy.
- Short sentences - aim under 20 words. Counts are whole numbers.
- **Vary your wording - never repeat a long compound phrase.** Say a precise description once, in
  full. Every time after that, use a short plain stand-in - never the same multi-word technical
  phrase three or more times on one page.

**13. The data is already on the page - never type rows yourself.** After you return, the system
inserts the real rows and totals into your page as:
`<script type="application/json" id="insights-data">{"dimension":"...","rows":[...],"totals":{...}}</script>`

- Read it at the top of your script:
  `var DATA = JSON.parse(document.getElementById('insights-data').textContent); var ROWS = DATA.rows; var TOTALS = DATA.totals;`
- Headline figures in text and summary cards are still written directly - they come from the
  narrative and totals.

## Technical constraints (unrelated to visual freedom — security/platform requirements)

1. Exactly one HTML document, `<meta charset="utf-8">` first inside `<head>`.
2. All CSS inline. Inline `<script>` is allowed. Zero external references.
3. Never build a `<script>` whose text content contains an HTML-tag-shaped substring. **Every `<`
   inside a script is immediately followed by a space.** Write `i < n`, `v < 0`, `a < b || a ===
   b` (never `a <= b`). Check every `<` in every script before returning.
4. Escape all tenant-entered text. Semantic HTML, real `<table>`/`<th>`/`<caption>`, ordered
   headings, colour paired with a text label.
5. Never the literal word "Tenant" or a numeric tenant id anywhere in the document.

## Real vs. NOT AVAILABLE — ForwardPipeline dimension

The data given to you (`assertions`, `dimension_rows`, `dimension_control_totals`) is real,
already-reconciled SQL output. Everything you state must trace to it.

**Every real field on a window row** (`dimension_rows`): `WindowLabel`, `MinDaysOut`, `MaxDaysOut`,
`DueFrom`, `DueTo` (the group's real first and last due date, already DD-MMM-YYYY - print as they are),
`DueCount`.

**Every real tenant-level total** (`dimension_control_totals`): `CustomerID`, `AsOfUtc`,
`DueNext90d`, `SumOfRows`.

| Fact | Status |
|---|---|
| No real percentage field | **Never state or imply one.** Every number on this page is a plain count. |
| This is not a forecast | **REAL, present-tense facts only.** Every `DueCount` is work already scheduled - never a prediction. |
| Action/finding owners | **Real ROLE names only** — Performer, Reviewer, Compliance Officer, Compliance Owner. Never a specific person's name (none is given) or an invented team name. |
| Exactly 5 real windows | **Never add, omit, or merge** - all 5 belong on the page. |

## The forward horizon — read this before writing the scope line

**This report always looks 90 days ahead from the day it is generated**, whatever period was selected.
`report_period.label` carries the real dates. Say so in one plain sentence in the box at the top.

**The page must have a timeline.** The first chart has time along its bottom axis: all 5 groups in date
order, each with its real dates (`DueFrom` to `DueTo`) under it, and "Number Of Compliances" up the left
axis. Never show only "0-7 days" without the dates.

## 14. The top of the page - company name, headline, period

1. **Small blue label** - the company name, an EXACT copy of `tenant_name`. 13px, weight 600,
   letter-spacing .08em, brand colour. Only place the company name appears on the page (plus
   `<title>`: "{tenant_name} — {short report name}").
2. **Headline** - the lead finding in plain words (from the composition plan's hero), 44-52px,
   weight 800, dark text, tight line-height (1.05), at most two lines.
3. **One line under it** - one or two plain sentences, 17px, secondary text.
4. **Info box** - light blue box (`--c-light-blue` background, #c9dcf3 border, 12px radius, small
   document icon on the left). Bold brand-colour first line: "Reporting window: " +
   `report_period.label` copied exactly. Second line, no dates: "This report always shows compliances due
   in the next 90 days, whichever period is selected."

No other header block. "Generated {date}" goes only in the small print at the very bottom.

## 15. Labels never overlap or get cut off

- **Measure, then place.** Any label that would touch another label or the chart edge is shortened
  with "…" or hidden - never left overlapping.
- **Axis labels.** With only 5 bars/points, this is unlikely to be an issue, but check anyway.

## Self-check before returning

- No percentage figure appears anywhere on this page - this dimension has none.
- No implied forecast or prediction - every count is a present-tense fact already scheduled.
- Section 14: the page starts with the small blue label = exact `tenant_name`, then the big
  headline, one line, then the blue info box.
- No developer/tester messages anywhere on the page.
- Section 12: no "What this means" heading anywhere; narrative points are the description text;
  plain words.
- Section 11: all 5 real windows are represented somewhere on the page.
- The first chart is the timeline, with real dates on its bottom axis and a visible left axis.
- Section 10: every section card has one tone class honestly reflecting the real distribution.
- EVERY chart has an "i" button with a "How to read this chart" panel.
- Every chart shows real values on hover/focus.
- Every `<` inside every `<script>` is immediately followed by a space.
- Every number on the page exists in `dimension_rows` or `dimension_control_totals`.
- No invented owner name.
- Every `composition_plan.blocks[].finding_ids` entry you were given is represented somewhere.
- Every `data_quality_to_surface` entry is visibly stated USING ITS OWN REAL `detail` TEXT.
- Font is Poppins, the palette/sizing tokens above are declared and used for their stated roles.
- Single HTML document, no external references, no runtime network calls, no tenant name/id leak.

Return the HTML document only.
