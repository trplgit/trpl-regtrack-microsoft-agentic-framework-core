using DurableTask.Core;
using Insights.Domain;
using Insights.Presentation;
using Insights.Worker.Orchestration.Activities;

namespace Insights.Worker.Orchestration;

/// <summary>
/// Wraps ReportCompositionPipeline's compose-reflect-narrate-reflect-gate-render-normalize-
/// sanitize-QA-persist sequence as a durable, crash-resumable, versioned orchestration
/// (CLAUDE.md build order item 11). Deterministic body only - every LLM call, every DB read,
/// every DateTime read lives in an activity (CLAUDE.md 6, spec 5).
/// </summary>
public sealed class InsightsReportOrchestrator : TaskOrchestration<PersistOutput, InsightsReportOrchestrationInput>
{
    public const string Name = "InsightsReportOrchestrator";

    /*  Bumped 1.0 -> 1.1 for build order item 14 (real persistence replacing PersistStubActivity) -
        RunTask's return type and its final ScheduleTask call both changed shape, which is exactly
        what CLAUDE.md 6's "orchestration versioning ON from day one" exists to protect: an in-flight
        1.0 instance replayed against this code would hit a non-determinism error otherwise. Safe to
        bump now - every 1.0 instance created so far is already terminal.

        Bumped 1.1 -> 1.2 for item 17's per-run token budget - ComposeOutput/ReflectOnComposition
        Output/NarrateOutput/ReflectOnNarrativeOutput/RenderHtmlOutput all gained a TotalTokens
        field. The ScheduleTask call SEQUENCE this method makes is unchanged (same activities, same
        order), so a bump is not strictly required by DTFx's replay check - bumped anyway, matching
        this file's own 1.0->1.1 precedent, since it costs nothing and removes any doubt. Safe now
        for the same reason: every prior instance is terminal.

        Bumped 1.2 -> 1.3 for design doc Sec.11.4 (Partial generation) - FetchDimensionsOutput
        gained FailedDimensions, and a new deterministic transform (PartialDimensionPlaceholder.
        InsertPlaceholders) now runs between the RenderHtml and Normalize ScheduleTask calls. The
        ScheduleTask call SEQUENCE is unchanged - same activities, same order - so again not
        strictly required, bumped anyway for the same reason as both prior bumps.

        [VERIFY BEFORE DEPLOY] unlike the 1.0->1.1 and 1.1->1.2 bumps, whether any 1.2 instance is
        still in-flight (Running/Pending) has not been checked this session - confirm against the
        real task hub before shipping this if that matters in the target environment.

        Bumped 1.3 -> 1.4 for design doc Sec.12.3 (per-tenant monthly circuit breaker + 80% alert)
        - a new ScheduleTask call (CheckTenantTokenBudgetActivity) now runs FIRST, before
        GatherScope, and a new try/finally wraps the rest of the body so RecordTenantTokenUsage
        Activity runs on every exit path. This DOES change the ScheduleTask call sequence (an
        extra call at the start, another at the end/on every unwind), unlike the two prior bumps -
        this one is load-bearing, not just precautionary. [VERIFY BEFORE DEPLOY] same as above:
        in-flight 1.3 instances not checked this session.

        Bumped 1.4 -> 1.5 for the real self-hosted Poppins fix: a new ScheduleTask call
        (InjectFontActivity, node 8a) now runs right after PartialDimensionPlaceholder's
        transform and before the first Normalize call. Load-bearing like the 1.3->1.4 bump -
        an extra call mid-sequence, not just a payload shape change. [VERIFY BEFORE DEPLOY]
        in-flight 1.4 instances not checked this session.

        Bumped 1.5 -> 1.6 for the composite score (CompositeScoreCalculator, PROVISIONAL formula
        - not yet reviewed with the business): a new ScheduleTask call (ComputeScoreActivity,
        node 4a) now runs right after FetchDimensions and before Compose. Load-bearing, same
        reasoning as 1.3->1.4 and 1.4->1.5 - an extra call mid-sequence. [VERIFY BEFORE DEPLOY]
        in-flight 1.5 instances not checked this session - no DB connection available while this
        was written.

        Bumped 1.6 -> 1.7: RenderHtmlInput gained an Assertions field (same reasoning as the
        1.1->1.2 TotalTokens bump - the ScheduleTask call SEQUENCE is unchanged, only the payload
        shape, so not strictly required by DTFx's replay check, bumped anyway per that same
        precedent). Render can now cite real numbers directly instead of only through Narrate's
        prose - closes the same class of gap the composite-score fabrication bug (1.5->1.6) found.
        [VERIFY BEFORE DEPLOY] in-flight 1.6 instances not checked this session.

        Bumped 1.7 -> 1.8: a new ScheduleTask call (ValidateFixedHolisticStructureActivity) now
        runs right after the second Normalize call and before PlaywrightQa. Load-bearing, same
        reasoning as 1.3->1.4/1.4->1.5/1.5->1.6 - an extra call mid-sequence, not just a payload
        shape change. Closes a real gap found live: a render can silently drop score-component
        cards or ship a fabricated tab-nav badge count on a data-blocked pane (see
        FixedHolisticStructureGate's own doc comment) - both are structural invariants (CLAUDE.md
        Sec.11), so this THROWS rather than just logging for later, unlike PlaywrightQa's cosmetic-
        only stance right after it. At the time this was added, a no-op on the plain MVP template
        then live in production (05_report_html.md had no score hero, no data-blocked pane) - safe
        to add now rather than waiting for the score-hero/fixed-tab template to leave the lab.
        [CORRECTED 2026-09-01] that plain template and its render path were removed the same day
        per explicit scoping - this gate is no longer a no-op for any path, it runs on every render
        unconditionally (see ValidateFixedHolisticStructureActivity's own doc comment). [VERIFY
        BEFORE DEPLOY] in-flight 1.7 instances not checked this session.

        Bumped 1.8 -> 1.9: the RenderHtmlActivity ScheduleTask call became ScheduleWithRetry (up
        to 3 attempts, 3s/2x backoff). Load-bearing - DTFx records retry attempts in the
        orchestration history differently from a single ScheduleTask call, so this changes the
        history shape for that call, not just a payload change. Found live: a render can fail on a
        transient network/timeout blip to the LLM provider, or on a one-off malformed/truncated
        response (now thrown from MafReportHtmlAgent.RenderAsync itself, inside this same retry
        boundary - see its own [BUG FOUND LIVE] note) - neither is a reason to fail the whole run,
        both were confirmed live the same afternoon this was added. Excludes
        OrchestrationRefusedException from retry on purpose - a deterministic refusal must never be
        retried, only a render that could plausibly come back different on a fresh attempt should
        be. [VERIFY BEFORE DEPLOY] in-flight 1.8 instances not checked this session.

        Bumped 1.9 -> 2.0 (minor bump number, but the biggest structural change this file has had):
        Fixed Holistic (FixedHolisticComposition, prompts/05_report_html_fixed_holistic.md) wired
        into production, gated behind a new explicit ReportType value
        ("fixed_holistic" = FixedHolisticComposition.ReportType) - a caller opts in, the existing
        "compliance_health" dynamic path is completely unchanged for every tenant not requesting
        it. When selected: ComposeActivity/ReflectOnCompositionActivity are skipped ENTIRELY (zero
        LLM calls, zero tokens) in favour of the deterministic FixedHolisticComposition.Build()
        call; Narrate/its reflection loop and PublishGate are UNCHANGED, shared by both paths.
        RenderHtmlActivity itself stays SINGLE-agent - a second IFixedHolisticReportHtmlAgent was
        tried and removed the same day it was added: once 05_report_html.md (the old
        "compliance_health" render prompt) was deleted per explicit scoping, there was only ever
        one IReportHtmlAgent left to pick between, so the branch was dead code (see that class's
        own [REMOVED 2026-09-01] comment). This DOES change the orchestration history shape for a "fixed_holistic" run (an
        entirely different set of ScheduleTask calls happen) - a full major-version-worthy change
        in spirit, kept as a minor bump only because DTFx versions the WHOLE orchestrator, not per
        report-type, and every "compliance_health" run's own history shape is byte-for-byte
        unchanged. [VERIFY BEFORE DEPLOY] in-flight 1.9 instances not checked this session - since
        no "fixed_holistic" instance could have existed before this bump (the report type did not
        exist), only in-flight "compliance_health" runs need checking, and their own call sequence
        did not change at all.

        Bumped 2.0 -> 2.1: a new ScheduleTask call (InjectCoverageScriptActivity, node 8b) now runs
        right after InjectFontActivity and before the first Normalize call - an extra call
        mid-sequence, not just a payload shape change, same load-bearing reasoning as every prior
        mid-sequence insertion in this file. Closes a real gap found live: the Coverage-tile
        driving script was previously something the render agent had to author correctly every
        run, and three separate live failures (DOMPurify's default script strip, DOMPurify's
        defensive strip of a script whose content contained HTML-tag-shaped text, and the render
        agent simply omitting it on a given attempt) all made tiles non-clickable in a real render
        despite the grid markup itself rendering fine - see CoverageScriptInjector's own [BUG
        FOUND LIVE] note. A no-op (returns input unchanged) on any document that never rendered a
        Coverage grid at all - safe on the "compliance_health" dynamic path and on any
        fixed_holistic run before Coverage's own dimension data exists. [VERIFY BEFORE DEPLOY]
        in-flight 2.0 instances not checked this session.

        Bumped 2.1 -> 2.2: a new ScheduleTask call (InjectCoverageGridActivity, node 8b) now runs
        right after InjectFontActivity and before InjectCoverageScriptActivity (renumbered to node
        8c) - an extra call mid-sequence, not just a payload shape change, same load-bearing
        reasoning as every prior mid-sequence insertion in this file. Closes a real gap found live:
        the render agent was hand-authoring the Coverage store grid (one &lt;button&gt; tile per
        real leaf branch) and silently drew a small SAMPLE (10 of 177 for tenant 29) instead of the
        full real population, while the chip/legend/KPI numbers elsewhere in the same document
        correctly stated the true counts - see CoverageGridInjector's own [BUG FOUND LIVE] note.
        A no-op on any document that never rendered the `di-covgrid-root` placeholder at all - safe
        on the "compliance_health" dynamic path and on any run where Location degraded.
        [VERIFY BEFORE DEPLOY] in-flight 2.1 instances not checked this session.

        Bumped 2.2 -> 2.3: a new ScheduleTask call (InjectCoverageCssActivity, node 8c, renumbering
        the driving-script injection to 8d) now runs right after InjectCoverageGridActivity - an
        extra call mid-sequence, not just a payload shape change, same load-bearing reasoning as
        every prior mid-sequence insertion in this file. Closes a real gap found live: the
        Coverage pane's 4 status colours (chip swatch, tile fill, detail pill) were the one
        remaining piece asked of the render agent as "declare these rules verbatim" - a real
        render shipped tiles as unfilled outline boxes and a colourless detail pill because that
        CSS silently dropped or malformed - see CoverageCssInjector's own [BUG FOUND LIVE] note.
        A no-op on any document that never rendered a Coverage grid at all.
        [VERIFY BEFORE DEPLOY] in-flight 2.2 instances not checked this session.

        Bumped 2.3 -> 2.4: the render-through-validate sequence (RenderHtmlActivity through
        ValidateFixedHolisticStructureActivity) is now wrapped in a bounded retry loop (up to 3
        attempts) that re-renders from scratch on a FIXED_HOLISTIC_STRUCTURE_INVALID refusal, instead
        of failing the whole run on the first one. Load-bearing - the ScheduleTask call sequence for
        any run that needed more than one render attempt is now longer than a 2.3 instance's history
        could replay against. Confirmed live on tenant 29: FixedHolisticStructureGate's own [BUG
        FOUND LIVE] Coverage-grid check (documented "found live twice" there) failed two consecutive
        manual runs with the identical violation before this fix - a per-call rendering miss, not a
        fixed-input defect, so a fresh render attempt is a legitimate retry here (see this loop's own
        doc comment). [VERIFY BEFORE DEPLOY] in-flight 2.3 instances not checked this session.

        Bumped 2.4 -> 2.5: new ReportType "dimension_selection" (DimensionSelectionComposition) -
        a caller-picked subset of dimensions, one pane each, no fixed 6-tab hero, no composite
        score. Load-bearing for that report type specifically: ComputeScoreActivity's ScheduleTask
        call is now conditionally SKIPPED (not just given different input) when
        ReportType == "dimension_selection", a real call-sequence change, not just a payload-shape
        one. Zero effect on any existing "fixed_holistic" or "compliance_health" instance - both
        keep calling ComputeScoreActivity exactly as before, so no in-flight instance of either type
        needs checking before this deploys. [VERIFY BEFORE DEPLOY] no "dimension_selection" instance
        could have existed before this bump (the report type did not exist), so nothing of that type
        needs checking either - first bump of this file where a new ReportType branch adds zero
        replay risk by construction.

        Bumped 2.5 -> 2.6: RenderHtmlInput gained DimensionRowsJson - payload-shape-only change,
        same reasoning as the 1.1->1.2 TotalTokens bump (the ScheduleTask call SEQUENCE is
        unchanged, only the payload shape, so not strictly required by DTFx's replay check, bumped
        anyway per that precedent). Fixes a real gap found live the same day as this fix: the render
        agent for ReportType "dimension_selection" was only ever given `assertions` (curated,
        top-5-capped) and never a dimension's complete real row set, so its own prompt instruction
        to "include a table of real rows" kept getting skipped - not a wording problem, a missing-
        data problem. [VERIFY BEFORE DEPLOY] in-flight 2.5 instances not checked this session.

        Bumped 2.6 -> 2.7: RenderHtmlInput gained DimensionControlTotalsJson - payload-shape-only
        change, same precedent as the 2.5->2.6 bump immediately above. Fixes the mirror-image gap:
        a dimension-specific render prompt (05_report_html_dimension_selection_department.md) asked
        for real tenant-level aggregates (the untagged/unassigned bucket's size) that live ONLY on
        a dimension's ControlTotals result set - never a named assertion, never derivable from Rows
        (confirmed live: the render agent correctly refused rather than fabricate a number it did
        not have - "I will not infer or invent those values from narrative prose or incomplete
        data"). [VERIFY BEFORE DEPLOY] in-flight 2.6 instances not checked this session.

        Bumped 2.7 -> 2.8: ValidateFixedHolisticStructureInput gained ReportType - payload-shape-only
        change, same precedent as 2.5->2.6/2.6->2.7. Fixes a real refusal found live the same day:
        ValidateFixedHolisticStructureActivity now SKIPS its evaluation entirely for any ReportType
        other than "fixed_holistic" (previously ran unconditionally on every render's HTML string,
        with no way to tell a real fixed_holistic score hero apart from a per-dimension prompt's
        legitimate, unrelated reuse of the same ".di-components" class - see
        FixedHolisticStructureGate's own corrected doc comment). [VERIFY BEFORE DEPLOY] in-flight 2.7
        instances not checked this session.

        Bumped 2.8 -> 2.9: a "dimension_selection" request naming exactly ["Entity"] is now
        translated to a plain "fixed_holistic" request (ReportType and RequestedDimensions both
        rewritten) in the very first lines of RunTask, before anything else reads either field.
        Load-bearing, NOT just a payload-shape change - every ScheduleTask call this run makes
        from that point on is the real fixed_holistic sequence (ComputeScoreActivity now runs
        instead of being skipped, Coverage-grid injectors receive real Location rows instead of
        null, ValidateFixedHolisticStructureActivity actually evaluates instead of no-op'ing,
        composition is FixedHolisticComposition.Build() instead of
        DimensionSelectionComposition.Build()) - the call sequence for an Entity-named
        dimension_selection request is now materially longer and different than a 2.8 instance's
        history would replay against. Real product parity, not a stylistic choice: the real
        Angular app has no dedicated Entity branch either (confirmed by reading
        detailed-insights.component.html/.ts) - Entity alone already meant "the full holistic
        view" there. [VERIFY BEFORE DEPLOY] no dimension_selection request naming exactly
        ["Entity"] could have taken any other path before this bump (the translation did not
        exist), so no in-flight instance of that specific shape needs checking; every other
        dimension_selection shape and every fixed_holistic instance is completely unaffected by
        this bump.

        Bumped 2.9 -> 3.0: a new ScheduleTask call (InjectBacklogAgeBarActivity, node 8e) now runs
        right after InjectCoverageScriptActivity and before the first Normalize call - an extra
        call mid-sequence, not just a payload shape change, same load-bearing reasoning as every
        prior mid-sequence insertion in this file. Closes a real gap found live: the segmented
        backlog age-bar (Tab 2 Card 2) was silently skipped in favour of the bigNumber-only
        fallback on two consecutive real tenant-29 runs, even with real BacklogAging bucket data
        available both times - same failure family as the Coverage-grid fix already in this file,
        now closed the same way (deterministic post-render injection instead of asking the render
        agent to author it). [VERIFY BEFORE DEPLOY] in-flight 2.9 instances not checked this
        session.

        Bumped 3.0 -> 3.1: a new ScheduleTask call (InjectBacklogAgeBarCssActivity, node 8f) now
        runs right after InjectBacklogAgeBarActivity and before the first Normalize call - same
        load-bearing reasoning as every prior mid-sequence insertion in this file. Closes a real
        gap found live: node 8e's deterministically-injected age-bar markup had no CSS anywhere in
        the whole pipeline (not in the render agent's prompt instructions, not injected by any
        activity), so it rendered with real bucket counts and real segment widths but zero colour
        and no bar chrome - same failure family as the Coverage CSS fix (node 8c) already in this
        file, closed the same way. [VERIFY BEFORE DEPLOY] in-flight 3.0 instances not checked this
        session.

        Bumped 3.1 -> 3.2: FetchDimensionsActivity now fetches a fifteenth dimension (ForwardRisk,
        usp_Insights_Dimension_ForwardRisk / sql/26 - already deployed and live in prod, not
        modified) - an extra SQL call inside that activity, plus a new ScheduleTask
        (InjectForwardLookActivity, node 8g) right after InjectBacklogAgeBarCssActivity. Wires the
        real carried_forward / clean_at_risk / healthy segment counts (the "already late today"
        figure the live demo shows) into Tab 5, deterministically - those counts are reconciled by
        the proc but carry no typed assertion, so they cannot travel through the render agent's
        assertion-only payload. [VERIFY BEFORE DEPLOY] in-flight 3.1 instances not checked this
        session.

        Bumped 3.2 -> 3.3: FetchDimensionsInput gained optional WindowStart/WindowEnd, and
        FetchDimensionsActivity now passes a concrete [start, end) window to
        GetTimelinessFYAsync / GetEvidenceIntegrityAsync - the deployed sql/23 + sql/25 procs now
        REQUIRE @WindowStart/@WindowEnd (they THROW 51177 / 51178 on NULL). Payload-shape-only for
        the orchestrator (same ScheduleTask sequence); the new fields default to null and the
        activity falls back to CURRENT-FY-TO-DATE, preserving today's numbers. **COORDINATED
        RELEASE**: this worker build and the sql/23 + sql/25 deploy must ship together - deploy
        either alone and TimelinessFY + EvidenceIntegrity fetch fails (degrades to a placeholder,
        report still ships) until both are in place. [VERIFY BEFORE DEPLOY] in-flight 3.2 instances
        not checked this session.

        Bumped 3.3 -> 3.4: InjectForwardLookActivity (node 8g) now also receives ForwardPipeline's
        control totals + rows (the 5 day-window bucket counts), and ForwardLookInjector renders
        the ENTIRE Tab 5 pane body deterministically - the `.di-kpi--fwd` card, the due figure,
        the segment breakdown AND the bucket chart. Was rendering only the 3-segment breakdown;
        the render agent kept dropping the rest of the pane on real tenants. Payload-shape change
        to InjectForwardLookInput (two new nullable fields); same ScheduleTask sequence.

        Bumped 3.4 -> 3.5: new ScheduleTask call (InjectForwardLookCssActivity, node 8h) right
        after node 8g. Once the render agent only authors the Tab 5 shell it stopped emitting the
        Tab 5 style block, so the injected `.di-fwd` bucket chart rendered with zero height. The
        CSS is 100% static - injected markup needs injected CSS, same as the age bar (8f) and
        Coverage. New call-sequence node.

        Bumped 3.5 -> 3.6: "compliance_health" (dynamic LLM composition - ComposeActivity /
        ReflectOnCompositionActivity) removed per explicit product direction 2026-09-11 -
        fixed_holistic and dimension_selection are the only two report types now. Any OTHER
        ReportType now throws OrchestrationRefusedException("UNSUPPORTED_REPORT_TYPE")
        immediately, instead of scheduling ComposeActivity/ReflectOnCompositionActivity (a real
        call-sequence change for that branch). [VERIFY BEFORE DEPLOY] every in-flight instance
        that could have taken this branch already had a DIFFERENT guaranteed failure ahead of it
        regardless - 05_report_html.md (compliance_health's own render prompt) was deleted
        2026-09-01, so RenderHtmlActivity has had no agent registered for any ReportType outside
        fixed_holistic/dimension_selection since then; no in-flight compliance_health instance
        could have completed successfully after that date. Check for one anyway before deploying -
        this bump makes its failure immediate (and free) instead of after spending real tokens.

        [TRIED AND REVERTED SAME DAY] briefly widened the Entity redirect below from Entity-ALONE
        to Entity-ANYWHERE (any RequestedDimensions list containing Entity, dropping every other
        requested dimension) - reverted before shipping: that silently discarded the other picks,
        never the actual intent. No version bump needed for the revert; 3.6's own call sequence for
        every case is unchanged from what it always was.

        [TRIED AND REVERTED SAME DAY] then tried a "stitch Entity into the same document" design
        (ComputeScoreActivity + full fetch whenever Entity was combined with other dimensions, a
        new render agent nesting a fixed_holistic mini-dashboard for Entity's block alongside plain
        sections for the rest) - reverted before shipping per final product direction: a real
        "Generate" click naming several dimensions produces one INDEPENDENT report PER dimension,
        not one combined document. That fan-out happens in RunEndpoints.cs, BEFORE anything is
        enqueued - every real "dimension_selection" orchestration instance now only ever has 0 or 1
        requested dimensions, same as this file's pre-existing Entity-ALONE redirect already
        assumed. No version bump needed for this revert either; nothing built on the interim design
        ever shipped.

        Bumped 3.6 -> 3.7: new InsightsReportOrchestrationInput field UseAnalystNarrative (default
        false, unchanged for every existing caller). When true AND the request is
        "dimension_selection" naming exactly one FreehandDimensions.Names member, the Narrating
        stage schedules ONE AnalyzeAndNarrateActivity call instead of NarrateActivity followed by
        the up-to-maxReflectionIterations ReflectOnNarrativeActivity/NarrateActivity loop - a real
        call-sequence change for that specific combination (see AnalyzeAndNarrateActivity's own doc
        comment and docs/superpowers/specs/2026-09-20-narrative-analyst-agent-design.md). Every
        other ReportType/dimension combination, and every existing caller that never sets this
        field, keeps calling NarrateActivity/ReflectOnNarrativeActivity exactly as before - zero
        history-shape change for any of those. [VERIFY BEFORE DEPLOY] no instance with
        UseAnalystNarrative=true could have existed before this bump (the field did not exist), so
        only in-flight dimension_selection freehand-dimension instances need checking, and their
        own call sequence (the v1 Narrate/Reflect loop) is completely unchanged by this bump.

        Bumped 3.7 -> 3.8: UseAnalystNarrative removed from InsightsReportOrchestrationInput. v2
        (AnalyzeAndNarrateActivity) is now the ONLY narrate path for the 5 freehand dimensions -
        real call-sequence change for that combination (was previously conditional on the now-
        removed flag, defaulting to the v1 Narrate/Reflect loop). Every other ReportType/dimension
        combination is completely unaffected - still the unchanged v1 loop. [VERIFY BEFORE DEPLOY]
        any in-flight dimension_selection freehand-dimension instance from a 3.7 build that had
        UseAnalystNarrative=false (the old default) would replay against a DIFFERENT call sequence
        under this version - check for in-flight instances of that shape specifically before this
        deploys; a 3.7 instance that had UseAnalystNarrative=true already matches 3.8's sequence
        exactly and needs no check.

        Bumped 3.8 -> 3.9: ValidateUserDimensionStructureActivity's ScheduleTask call removed from
        the dimension_selection render-retry loop entirely - a real call-sequence change, same
        class as 3.7->3.8's removal. Users joined FreehandDimensions.Names 2026-09-23 (agent-decided
        structure now, like every other freehand dimension), so the fixed-template structural
        invariants that activity checked (4 named tabs, donut, role strip, lens toggle) no longer
        describe what this dimension ever renders - keeping the call would refuse every real
        freehand Users render. [VERIFY BEFORE DEPLOY] any in-flight 3.8 dimension_selection:Users
        instance expects this ScheduleTask call in its history; replaying it under 3.9 (which never
        schedules it) is a real non-determinism mismatch - check for in-flight instances of that
        exact shape before this deploys. Every other ReportType/dimension combination never took
        this branch at all (guarded internally on ReportType+RequestedDimensions), so is completely
        unaffected.

        Bumped 3.9 -> 4.0: new InsightsReportOrchestrationInput fields WindowStart/WindowEnd, passed
        straight through into FetchDimensionsInput (which already had these fields since 3.2->3.3,
        just never fed by anything real). Payload-shape-only for the orchestrator itself (same
        ScheduleTask sequence) - the real threading work is in RunEndpoints (resolves the request's
        Period string via ReportPeriodResolver before enqueueing) and FetchDimensionsActivity
        (Act/Event now also take a real window, sql/11 + sql/14 deployed to UAT requiring it).
        Both fields default to null, so every existing caller (tests, the CLI trigger, any in-flight
        3.9 instance) keeps its exact current behaviour - TimelinessFY/EvidenceIntegrity still fall
        back to current-FY-to-date, and Act/Event were never reachable via the public API's
        dimension_selection path with a real window before this release either way, so there is no
        in-flight instance whose history this could contradict. **COORDINATED RELEASE**: this
        worker build and the sql/11 + sql/14 deploy must ship together, same reasoning as 3.2->3.3 -
        deploy either alone and Act/Event fetch fails (degrades to a placeholder, report still
        ships) until both are in place.

        Bumped 4.0 -> 4.1: PersistInput (scheduled at the SAME position, same ScheduleTask call -
        payload-shape-only, not a call-sequence change) gains input.RequestedDimensions, which
        PersistActivity now writes into the new GeneratedReport.RequestedDimensions column (sql/33,
        deployed to UAT 2026-09-25) - the real replacement for the interim Period "::dim=" suffix
        EfCooldownRepository used to parse (see ReportDimensionKey's own doc comment). Trailing
        optional field, defaults null, so an in-flight 4.0 instance replays identically.
        **COORDINATED RELEASE, HARDER FAILURE MODE THAN 3.9->4.0's**: sql/33 MUST be live before
        this worker build deploys - unlike Act/Event's window params (which degrade to a
        placeholder if the SQL isn't there yet), a worker writing RequestedDimensions against a
        database that lacks the column gets a hard EF "Invalid column name" error on EVERY SINGLE
        PersistActivity call, breaking ALL report persistence, not just one dimension. sql/33 is
        additive-only (nullable column, permissive CHECK) and was deployed to UAT ahead of this code
        specifically so this ordering constraint is already satisfied there - verify it is live in
        any OTHER environment before this worker build ships to it.

        Bumped 4.1 -> 4.2: AnalyzeAndNarrateInput (scheduled at the SAME position, same
        ScheduleTask call - payload-shape-only) gains WindowStart/WindowEnd, threaded straight from
        input.WindowStart/WindowEnd (already on this orchestrator's own input) into
        ReadOnlySqlFetchTool's #scoped narrowing - closes a real gap where a live SQL tool call
        during narrate saw the tenant's full all-time data even when the dimension's own fetch was
        window-scoped. Trailing optional fields, default null, so an in-flight 4.1 instance replays
        identically - no coordinated release needed, this is C#-only, no new SQL dependency.

        Bumped 4.2 -> 4.3: a NEW conditional ScheduleTask call, BuildReasoningTraceActivity, added
        immediately after PersistActivity - a real call-sequence change, not payload-shape-only.
        Only reachable when freehandDimensionName is not null (the same single-dimension freehand
        gate AnalyzeAndNarrateActivity already uses) - every fixed_holistic/multi-dimension/non-
        freehand run's call sequence is completely unchanged. PersistOutput also gains
        GeneratedAtUtc (the real timestamp this report's row/blob were built with, including on the
        redelivery/lost-the-race short-circuit paths, which now look it up rather than assuming a
        freshly re-derived DateTime.UtcNow) - needed so the new activity's reasoning-trace blob path
        matches what ReportContentService will later re-derive from GeneratedReport.GeneratedAtUtc.
        [VERIFY BEFORE DEPLOY] any in-flight 4.2 freehand-single-dimension instance replaying past
        its own PersistActivity call under 4.3 would now also expect this new ScheduleTask call in
        its history - check for in-flight instances of that exact shape before this deploys, same
        reasoning as every other additive-call-sequence bump in this file's own history.
        [UPDATED 2026-09-26] BuildReasoningTraceActivity's collaborators (IReasoningExplainerAgent,
        IReasoningTraceStore) are now WIRED FOR REAL in PaidReportAgentsRegistration.cs/
        WorkerRegistration.cs (gpt-4o-mini on the same Llm:Maf endpoint/key, same blob container the
        report itself uses) - it is NO LONGER inert on a normally-configured host. Every freehand-
        single-dimension run now bills one extra small-model call and one extra blob write after
        persist. Still fails soft (never blocks/fails the real report) and still resolves to a true
        no-op ONLY on a host that genuinely has none of those services registered.

        Bumped 4.3 -> 4.4: new ScheduleTask call, InjectNumberFormulaActivity (node 8i), runs right
        after InjectForwardLookCssActivity and before the first Normalize call - an extra call
        mid-sequence, not just a payload shape change, same load-bearing reasoning as every prior
        mid-sequence insertion in this file. Closes a real gap found live: the per-number "i"
        formula/definition hover-link (reference: a real product screenshot showing a hover-link on
        each KPI number revealing its formula) was tried twice as a render-prompt instruction
        across 3 real tenant-1285 Licence renders and NEVER once produced the markup - this
        freehand dimension's layout varies too much per run for a free-text instruction to have a
        reliable anchor (confirmed live: even the outer container class differed -
        "report-stack"/"report"/"sections" - across the 3 runs). Same class of problem
        InjectCoverageGridActivity/InjectBacklogAgeBarActivity already solved for their own pieces,
        closed the same way here: build it from the real, already-reconciled Licence totals/rows
        deterministically (LicenceNumberFormulas.Build -> NumberFormulaInjector.Inject) instead of
        asking the render agent to author it. No-op (empty Figures list) for every
        ReportType/dimension combination other than dimension_selection:Licence - narrow trial
        scope on purpose. [VERIFY BEFORE DEPLOY] in-flight 4.3 instances not checked this
        session.

        [ADDED 2026-09-30] Multi-version dispatch is now available - see docs/superpowers/specs/
        2026-09-30-orchestrator-multi-version-dispatch-design.md. From the NEXT bump onward: before
        changing Version below, copy this file into Orchestration/Archived/
        InsightsReportOrchestratorV{old}.cs, rename the class, strip its changelog to one frozen-
        header line, and add it to WorkerRegistration.OrchestrationRegistrations under its OLD
        version string. This is what lets an in-flight run from the outgoing version keep running
        to completion across this deploy, instead of becoming permanently stuck (the 2026-09-30
        incident this whole mechanism exists to prevent - see PROJECT_STATE_HANDOFF.md section 1a).
        Retire the frozen class later via tools/DrainCheck, once it reports zero in-flight instances
        under that version - no forced timeline, and multiple frozen versions may coexist if a
        second bump happens before the first has drained.

        [ADDED 2026-09-30, code review finding] Freezing this FILE does not freeze whatever
        Insights.Domain helpers RunTask below calls directly (in-process, not via ScheduleTask) -
        FreehandDimensions.Names, FixedHolisticComposition.Build/.Dimensions,
        DimensionSelectionComposition.Build. A frozen instance replays against whatever those
        classes look like NOW, not what they looked like when it was frozen - same residual-risk
        category as activities (see the spec's section 3.4), not something the freeze step protects
        against. This already changed once for exactly this reason (Users joining
        FreehandDimensions.Names drove the 3.8 -> 3.9 bump) - if a future bump touches one of these
        again while an earlier frozen version is still draining, that is worth a second look before
        assuming the freeze alone is sufficient.

        Bumped 4.4 -> 4.5, FIRST REAL USE of the freeze-on-bump process above (4.4 archived verbatim
        to Orchestration/Archived/InsightsReportOrchestratorV44.cs, registered under "4.4" in
        WorkerRegistration.cs): BuildReasoningTraceActivity (node 12b) now ALSO fires for
        fixed_holistic (Entity), not just the freehand single-dimension path - real ScheduleTask call
        sequence change (that node was previously skipped outright for fixed_holistic runs, gated on
        `freehandDimensionName is not null`; the gate is now `freehandDimensionName is not null ||
        input.ReportType == FixedHolisticComposition.ReportType`), load-bearing like every prior
        mid-sequence change in this file. Entity has no single CompositionPlan/Assertions-for-one-
        dimension shape (fixed_holistic spans up to 15 dimensions) - BuildReasoningTraceInput gained
        a trailing-optional AllDimensionDataJson (dimension name -> {Rows, ControlTotals} JSON) used
        INSTEAD OF DimensionRowsJson/DimensionControlTotalsJson when present; DimensionName is passed
        as "Entity" for this path (matches ReportTypeRouter's own redirect naming). [VERIFY BEFORE
        DEPLOY] in-flight 4.4 instances not checked this session - the frozen 4.4 class is what lets
        them keep running unaffected regardless.

        Bumped 4.5 -> 4.6: new ScheduleTask call sequence after PlaywrightQaActivity and before
        SetStage(Complete) - InteractiveTileQaActivity (tile-by-tile interactive-element check) and,
        only when it finds something, a new bounded patch loop (PatchRenderActivity -> Normalize ->
        Sanitize -> InteractiveTileQaActivity again, up to maxPatchAttempts=3), independent of the
        existing maxRenderAttempts full-regenerate loop above. On exhaustion: Cosmetic-only findings
        ship with the last patched HTML (same posture as LAYOUT_OVERLAP's own last-attempt exception);
        any surviving Functional finding refuses under a new reason code, INTERACTIVE_ELEMENT_BROKEN.
        See docs/superpowers/specs/2026-10-07-interactive-tile-qa-design.md. [VERIFY BEFORE DEPLOY]
        in-flight 4.5 instances not checked this session - the frozen 4.5 class is what lets them keep
        running unaffected regardless.

        Bumped 4.6 -> 4.7: removed the whole-page VisionQaActivity gate (its ScheduleTask call and
        its own VISUAL_DEFECT_DETECTED retry-the-whole-render check) from inside the render-retry
        loop - user decision, superseded by InteractiveTileQaActivity's tile-by-tile check further
        down (unconditional, already present since 4.6). A real lab run against a live report found
        genuine defects (a broken pagination counter, inert hover/scroll controls) the whole-page
        gate's own framing was never positioned to catch; keeping both was judged redundant.
        VisionQaActivity.cs/MafVisionQaAgent/IVisionQaAgent are left in place, just no longer
        scheduled from here. [VERIFY BEFORE DEPLOY] in-flight 4.6 instances not checked this
        session - the frozen 4.6 class is what lets them keep running unaffected regardless.

        Bumped 4.7 -> 4.8: new ScheduleTask call (InjectFontActivity, already used once for the
        initial render) now also runs inside the patch loop, right after PatchRenderActivity and
        before Normalize, on every patch attempt - up to 3 extra calls mid-sequence, load-bearing
        like every prior mid-sequence insertion in this file. Found live: a real Motul BacklogAging
        report shipped with its self-hosted font silently broken - PatchRenderActivity re-sends the
        WHOLE document (by that point already carrying the ~30KB of real, opaque base64 glyph data
        InjectFontActivity embeds) through an LLM call asked to "patch the findings, preserve
        everything else"; the LLM dropped 2 of the 3 weight blocks entirely and corrupted the one
        it kept (one character short of the real file - enough to break WOFF2 decoding, so the
        browser fell back to a system font with no visible error). The font block is now stripped
        (PoppinsFontInjector.Strip, a pure string transform, same determinism treatment as
        PartialDimensionPlaceholder.InsertPlaceholders above) before each patch call, so the LLM
        never has to touch it, and re-injected via this new ScheduleTask call right after. [VERIFY
        BEFORE DEPLOY] in-flight 4.7 instances not checked this session - the frozen 4.7 class is
        what lets them keep running unaffected regardless.

        [2026-10-09, FOUND LIVE - NO bump, stays 4.8] Same patch loop, second data-loss class: the
        #insights-data block (DimensionDataInjector - the real rows/totals every chart on a
        single-dimension page draws from) was ALSO being round-tripped through the patch LLM call.
        Three real tenant-1271 reports (Users, Act, Licence) shipped marked complete with
        "rows":[] and every row-driven tile blank. Fix: DimensionDataInjector.Strip before each
        PatchRenderActivity call and DimensionDataInjector.Inject on its output (both pure string
        transforms inline, no new ScheduleTask - hence no bump: the activity call sequence is
        byte-identical, only the payload handed to InjectFontActivity changes), plus a final
        deterministic DimensionDataInjector.RowsLost gate before PersistActivity that refuses under
        DATA_BLOCK_LOST rather than ship a page whose charts have no data.

        [2026-10-09, same day - NO bump, stays 4.8] Patch loop made bounded and best-effort, per the
        ADR in docs/superpowers/specs/2026-10-09-tile-qa-patch-loop-rework.md. Measured live: 0 of 6
        runs converged, Act spent 75 min inside InteractiveTileQaActivity. Changes, every one of them
        either payload-only, activity-internal, or a branch on a NEW trailing-optional output field
        whose null value reproduces this exact 4.8 path (so recorded histories replay unchanged):
          - InteractiveTileQaOutput: + PatchDisabled / PageErrors / Truncated / TotalTokens / Disabled.
            PatchDisabled=true skips the loop; a new PageError after a patch reverts it; vision
            tokens are now charged (without refusing).
          - PatchRenderOutput: + Outcome / PatchedCardOrdinals / UnpatchableCardOrdinals /
            RejectReason. Outcome other than "patched" (or null, the 4.8 shape) stops the loop;
            PatchedCardOrdinals scopes the re-verify (InteractiveTileQaInput.OnlyCardOrdinals) and
            the open-findings merge (MergeOpenFindings).
          - In-loop budget: charge-then-stop instead of ChargeAndCheck; in-loop InjectFont/Normalize/
            Sanitize failures revert and stop instead of failing the run. Both replay-safe: the old
            outcome on those paths was terminal.
          - PersistInput/PersistOutput: + TileQaSummary (one structured warning with the ReportId;
            echoed on the terminal Output).
        Scoped card patching (ScopedPatchSplicer), the before/after PatchIntegrityGate, element
        sampling, timeouts and the Presentation:TileQa kill switches all live in the activities.
        maxPatchAttempts stays 3 and no ScheduleTask was added, moved or removed. */
    public const string Version = "4.8";

    // KNOWN LIMITATION, not an oversight: input.Scope (entity-level sub-scoping) is used for
    // persistence's index row (ScopeDescriptor) but not threaded into the dimension queries
    // themselves - IDimensionRepository's methods take the caller's FULL tenant scope (userId,
    // customerId) with no entity-narrowing parameter. Still true, unrelated to the window work
    // above. Period selection is now PARTIALLY wired (see the 4.0 bump note): TimelinessFY,
    // EvidenceIntegrity, Act and Event take a real [WindowStart, WindowEnd) window resolved
    // server-side from the request's Period string; the other eleven dimensions remain
    // deliberately cumulative (2026-09-24 design decision - scoping them would hide standing risk
    // rather than reveal it, not an oversight). Wiring real entity-level scope filtering is out of
    // scope for this slice; flagged here so it stays a visible decision, not a silent gap.

    private InsightsRunStage _stage = InsightsRunStage.Gathering;
    private int _stagesComplete;
    private const int StagesTotal = 7;

    public override async Task<PersistOutput> RunTask(OrchestrationContext context, InsightsReportOrchestrationInput input)
    {
        // [ADDED 2026-09-09] "Entity" special case, decided explicitly: the real Angular product
        // has no dedicated per-dimension branch for Entity at all (confirmed by reading
        // the detailed-insights component directly - of Entity, User, Department, Location,
        // Statutory and Internal, only User and Department get one, and
        // Entity itself just falls through to the plain full holistic view). A
        // "dimension_selection" request naming Entity alone is therefore translated, right here,
        // into a plain "fixed_holistic" request before anything else reads ReportType or
        // RequestedDimensions - every other branch in this file (composition, dimension fetch
        // scope, ComputeScoreActivity's skip condition, the render-agent key lookup, the
        // dimension_rows/dimension_control_totals threading) already keys off those two fields
        // consistently, so this single rewrite is the whole fix - no other line needs to know
        // Entity was ever mentioned. Sambram never built a per-dimension Entity template for this
        // reason - the real product doesn't have one to model it on.
        //
        // [TRIED AND REVERTED SAME DAY, 2026-09-11] briefly widened to "Entity anywhere in the
        // list redirects the WHOLE request, dropping every other requested dimension" - reverted:
        // that silently discarded the other picks. Back to Entity-ALONE-only until a real design
        // for "Entity renders as its own fixed_holistic-style section, others keep their normal
        // dimension_selection sections, in ONE combined document" exists - a bigger change than
        // this single-ReportType-per-run rewrite can express.
        if (input.ReportType == DimensionSelectionComposition.ReportType
            && input.RequestedDimensions is ["Entity"])
        {
            input = input with { ReportType = FixedHolisticComposition.ReportType, RequestedDimensions = null };
        }

        const int maxReflectionIterations = 2; // matches Agents:MaxReflectionIterations' documented default.

        // Item 17's per-run token budget (design doc Sec.12.3): "a single report exceeding its
        // expected envelope aborts to the gate-refusal path rather than running away."
        // [CHANGED 2026-10-02] Was a hardcoded 250,000 that ignored Budget:PerRunTokenCeiling
        // entirely - raising it in deployed appsettings had no effect (found live: tenant 1008
        // Users runs refused at 337,647 tokens on the 2nd render attempt). Now set from
        // CheckTenantTokenBudgetActivity's OUTPUT below (it reads the config; the orchestrator body
        // cannot, CLAUDE.md 6). The default only applies to runs recorded before that output field
        // existed, which replay with the value they started with.
        const long legacyPerRunTokenCeiling = 250_000;
        var perRunTokenCeiling = legacyPerRunTokenCeiling;
        var runTotalTokens = 0L;

        void ChargeAndCheck(long tokens)
        {
            runTotalTokens += tokens;
            if (runTotalTokens > perRunTokenCeiling)
                throw new OrchestrationRefusedException(
                    "BUDGET_EXCEEDED",
                    "We couldn't generate this report to our accuracy standard. Our team has been notified.",
                    internalDiagnostics: [$"Per-run token budget exceeded: {runTotalTokens} tokens billed so far, ceiling is {perRunTokenCeiling}."]);
        }

        // [ADDED 2026-10-09] After a SCOPED patch (the activity says which card ordinals it touched),
        // only those cards were re-verified: keep every still-open finding on an untouched card, and
        // replace the patched cards' findings with whatever the re-verification reported. Pure.
        static IReadOnlyList<TileFinding> MergeOpenFindings(
            IReadOnlyList<TileFinding> previous, IReadOnlyList<int> patchedOrdinals, IReadOnlyList<TileFinding> reverified)
        {
            var patched = new HashSet<int>(patchedOrdinals);
            var merged = previous.Where(f => TileCards.OrdinalOf(f) is not { } o || !patched.Contains(o)).ToList();
            merged.AddRange(reverified);
            return merged;
        }

        // Node 0 - design doc Sec.12.3's per-tenant monthly circuit breaker, run FIRST and OUTSIDE
        // the try/finally below: cheapest-gate-first ordering (CLAUDE.md 4's entitlement-gate
        // precedent) - a tenant already over its monthly ceiling costs nothing further, not even a
        // scope lookup, and (since nothing has been charged yet at this point) there is nothing
        // for RecordTenantTokenUsageActivity to record on this path either.
        var budgetCheck = await context.ScheduleTask<CheckTenantTokenBudgetOutput>(typeof(CheckTenantTokenBudgetActivity).Name, "1.0",
            new CheckTenantTokenBudgetInput(input.TenantId, context.CurrentUtcDateTime));
        perRunTokenCeiling = budgetCheck.PerRunTokenCeiling ?? legacyPerRunTokenCeiling;

        try
        {
            // [ADDED 2026-09-08] Fail closed rather than silently falling back to "all fourteen
            // dimensions" if a caller requests dimension_selection without actually naming any -
            // CLAUDE.md non-negotiable #2. Checked before Gathering, same "cheapest gate first"
            // ordering as the token-budget/entitlement gates above.
            if (input.ReportType == DimensionSelectionComposition.ReportType
                && input.RequestedDimensions is not { Count: > 0 })
            {
                throw new OrchestrationRefusedException(
                    "NO_DIMENSIONS_REQUESTED",
                    "We couldn't generate this report to our accuracy standard. Our team has been notified.",
                    internalDiagnostics: ["ReportType 'dimension_selection' requires a non-empty RequestedDimensions list."]);
            }

            SetStage(InsightsRunStage.Gathering);
            var gathered = await context.ScheduleTask<GatherScopeOutput>(typeof(GatherScopeActivity).Name, "1.0", new GatherScopeInput(input.UserId, input.TenantId));

            SetStage(InsightsRunStage.Validating);
            var dimensions = await context.ScheduleTask<FetchDimensionsOutput>(typeof(FetchDimensionsActivity).Name, "1.0",
                new FetchDimensionsInput(input.UserId, input.TenantId, input.RequestedDimensions, input.WindowStart, input.WindowEnd));

            // [ADDED 2026-09-08] The composite score is a whole-tenant, fixed-holistic concept
            // (CompositeScoreCalculator throws if literally no component can be computed at all) -
            // not something that means anything for an arbitrary caller-picked subset of
            // dimensions, and a subset that happens to map to zero scoring components would refuse
            // the whole run over a score nobody asked to see. Skipped entirely for
            // dimension_selection, same "skip what this report type does not need" precedent
            // FixedHolisticComposition's own branch below already sets for ComposeActivity.
            if (input.ReportType != DimensionSelectionComposition.ReportType)
            {
                // Node 4a - deterministic (CLAUDE.md 6/CompositeScoreCalculator's own doc comment: an
                // agent may only CITE a score, never compute one). Folded into the SAME assertions list
                // every downstream activity already reads via `dimensions`, as ordinary typed
                // Assertion records - no new plumbing needed on Compose/Narrate's input shape.
                var scoreResult = await context.ScheduleTask<ComputeScoreOutput>(typeof(ComputeScoreActivity).Name, "1.0",
                    new ComputeScoreInput(dimensions.DimensionResults));
                // Merged into BOTH: DimensionResults so ComposeActivity's own LLM input actually
                // contains it (see ComputeScoreOutput's doc comment - this was found missing live),
                // and Assertions so Reflect/Narrate/PublishGate see it too.
                var dimensionResultsWithScore = new Dictionary<string, string>(dimensions.DimensionResults) { ["Score"] = scoreResult.ScoreDimensionResultJson };
                dimensions = dimensions with
                {
                    DimensionResults = dimensionResultsWithScore,
                    Assertions = dimensions.Assertions.Concat(scoreResult.Assertions).ToList(),
                };
            }

            SetStage(InsightsRunStage.Composing);
            // Fixed Holistic (ReportType "fixed_holistic") and DimensionSelection (ReportType
            // "dimension_selection") both skip real composition - structure is deterministic C#
            // (FixedHolisticComposition.Build / DimensionSelectionComposition.Build), not an LLM
            // decision, by design (see either class's own doc comment: there is no judgement call
            // to make once either "always these six tabs" or "exactly the dimensions the caller
            // named" is already decided). Pure functions, no I/O/clock/randomness of their own -
            // safe directly in the orchestrator body, same as PartialDimensionPlaceholder elsewhere
            // in this file. Zero tokens spent on composition for either path - nothing to
            // ChargeAndCheck.
            CompositionPlan plan;
            // [ADDED 2026-09-20] Captured here (composition already parses this exact JSON for the
            // freehand dimensions below) so the Narrating stage's AnalyzeAndNarrateActivity branch
            // does not need to re-parse dimensions.DimensionResults itself. Null for every other
            // ReportType/dimension combination - UseAnalystNarrative is a no-op there regardless of
            // its value (see InsightsReportOrchestrationInput.UseAnalystNarrative's own doc comment).
            string? freehandDimensionName = null;
            string? freehandRowsJson = null;
            string? freehandControlTotalsJson = null;
            // [ADDED 2026-09-26] Same hoisting reasoning as the two fields above - needed again,
            // much further down, by BuildReasoningTraceActivity after persist.
            string? freehandDataQualityJson = null;
            if (input.ReportType == FixedHolisticComposition.ReportType)
            {
                plan = FixedHolisticComposition.Build();
            }
            else if (input.ReportType == DimensionSelectionComposition.ReportType
                && input.RequestedDimensions is [var soleDimension] && FreehandDimensions.Names.Contains(soleDimension))
            {
                // [ADDED 2026-09-14] Real LLM composition for exactly these four dimensions -
                // see FreehandDimensions' own doc comment for why. dimensions.DimensionResults[d]
                // already carries Rows/ControlTotals/DataQuality as one serialized JSON object
                // (DimensionResult<,>'s own shape) - same raw source dimensionRowsJson/
                // dimensionControlTotalsJson extract from further below for render, pulled here
                // too since composition needs it earlier in the pipeline.
                // [ADDED 2026-09-14, STABILITY REVIEW] Real LLM call, same transient-failure risk
                // class as RenderHtmlActivity - a network blip or one-off malformed response used
                // to fail the WHOLE run outright here, no retry, unlike render. Same RetryOptions
                // shape as render's own ScheduleWithRetry: 3 attempts, exponential backoff, never
                // retrying a deterministic OrchestrationRefusedException (this activity does not
                // throw that today, but the filter is what keeps it true if that ever changes -
                // same reasoning as render's own comment on this exact pattern).
                var dimensionJson = System.Text.Json.JsonDocument.Parse(dimensions.DimensionResults[soleDimension]).RootElement;
                freehandDimensionName = soleDimension;
                freehandRowsJson = dimensionJson.GetProperty("Rows").GetRawText();
                freehandControlTotalsJson = dimensionJson.GetProperty("ControlTotals").GetRawText();
                freehandDataQualityJson = dimensionJson.GetProperty("DataQuality").GetRawText();
                var composeResult = await context.ScheduleWithRetry<ComposeFreehandDimensionOutput>(
                    typeof(ComposeFreehandDimensionActivity).Name, "1.0",
                    new RetryOptions(TimeSpan.FromSeconds(3), maxNumberOfAttempts: 3)
                    {
                        BackoffCoefficient = 2.0,
                        Handle = ex => ex is not OrchestrationRefusedException,
                    },
                    new ComposeFreehandDimensionInput(
                        soleDimension, dimensions.Assertions, dimensions.Findings,
                        freehandRowsJson, freehandControlTotalsJson,
                        freehandDataQualityJson,
                        input.Priority, input.ReqId));
                ChargeAndCheck(composeResult.TotalTokens);
                plan = composeResult.Plan;
            }
            else if (input.ReportType == DimensionSelectionComposition.ReportType)
            {
                plan = DimensionSelectionComposition.Build(input.RequestedDimensions!);
            }
            else
            {
                // [REMOVED 2026-09-11] "compliance_health" (the original dynamic, LLM-composed
                // path - ComposeActivity/ReflectOnCompositionActivity, 01_composition.md/
                // 02_composition_reflection.md) is gone: fixed_holistic and dimension_selection
                // are the only two report types now, per explicit product direction. This was
                // ALREADY a guaranteed-to-fail dead end in practice before this change -
                // 05_report_html.md (compliance_health's own render prompt) was deleted
                // 2026-09-01, so RenderHtmlActivity has had no agent registered for any ReportType
                // outside those two since then (see its own doc comment); a compliance_health
                // request would spend real Compose/Reflect tokens and THEN throw
                // "No render agent registered". Failing here, before spending any tokens, is
                // CLAUDE.md non-negotiable #2 (fail closed, fail loud) applied to the same gap.
                throw new OrchestrationRefusedException(
                    "UNSUPPORTED_REPORT_TYPE",
                    "This report type is not supported.",
                    internalDiagnostics: [$"ReportType '{input.ReportType}' is neither '{FixedHolisticComposition.ReportType}' nor '{DimensionSelectionComposition.ReportType}' - dynamic composition (compliance_health) was removed 2026-09-11."]);
            }

            // [ADDED 2026-09-30, DISABLED SAME DAY] Node 8i's figures. Built and proven live
            // (14/14 real fields rendered correctly, commit d9e3968) but the user asked for the
            // bottom-of-page reference strip to be taken back out of the report after seeing it -
            // they want the INLINE percentage hover-link (section 7b in the Licence render prompt)
            // instead, not a separate strip. Left at `[]` unconditionally rather than deleting the
            // feature outright: NumberFormulaInjector/LicenceNumberFormulas/InjectNumberFormulaActivity
            // are still real, tested, reusable code (Insights.UnitTests) - only this one call site
            // is disabled. Node 8i itself (further down) still runs every time, correctly no-ops on
            // an empty list.
            IReadOnlyList<NumberFormulaInjector.Figure> numberFormulaFigures = [];

            // [ADDED 2026-10-01] Entity/fixed_holistic Hero score hover-link data (node 8i below) -
            // built from the SAME A-SCORE-* assertions ComputeScoreActivity already emitted earlier
            // in this run (dimensions.Assertions), never re-derived or guessed. Null/empty for
            // every other ReportType - same narrow-scope-on-purpose pattern as numberFormulaFigures
            // immediately above (Licence only). Trailing-optional fields on InjectNumberFormulaInput,
            // same already-scheduled node 8i - no new orchestrator node, no version bump needed.
            // [FIX 2026-10-01, found live against a real render] Real component scores are
            // fractional (e.g. 94.7) - an (int) cast here silently truncated them before this was
            // ever actually rendered against real data.
            decimal? entityCompositeScore = null;
            IReadOnlyList<EntityScoreFormulaInjector.ScoreComponent> entityScoreComponents = [];
            if (input.ReportType == FixedHolisticComposition.ReportType)
            {
                var compositeAssertion = dimensions.Assertions.FirstOrDefault(a => a.AssertionId == "A-SCORE-composite");
                if (compositeAssertion is not null)
                {
                    entityCompositeScore = compositeAssertion.Value;
                    entityScoreComponents = dimensions.Assertions
                        .Where(a => a.AssertionId.StartsWith("A-SCORE-", StringComparison.Ordinal) && a.AssertionId != "A-SCORE-composite")
                        .Select(a => new EntityScoreFormulaInjector.ScoreComponent(
                            HumanizeScoreComponentName(a.AssertionId["A-SCORE-".Length..]),
                            a.Value,
                            a.ComparatorValue ?? 0m))
                        .ToList();
                }
            }

            SetStage(InsightsRunStage.Narrating);
            NarrativeResult narrative;
            if (freehandDimensionName is not null)
            {
                // [REPLACED 2026-09-21] v2 is now the ONLY narrate path for the 5 freehand
                // dimensions - v1 (NarrateActivity/ReflectOnNarrativeActivity) no longer runs for
                // them at all, not even as a fallback. This was previously opt-in behind
                // InsightsReportOrchestrationInput.UseAnalystNarrative (now removed - every caller
                // gets v2 unconditionally for these 5 dimensions, no toggle). One call does
                // Narrate's and Reflect's jobs (self-reflection is inside
                // prompts/v2/03_narrative_analyst.md itself) - see AnalyzeAndNarrateActivity's own
                // doc comment. maxReflectionIterations' loop below is skipped entirely on this
                // path, not run with a trivial single pass. v1 is UNCHANGED and still the only path
                // for every other ReportType/dimension combination (fixed_holistic, Users, multi-
                // dimension dimension_selection) - AnalyzeAndNarrateActivity was never designed for
                // those shapes.
                //
                // [KNOWN GAP, NOT YET FIXED] row_refs_used can cite a real-but-irrelevant member not
                // actually discussed in the prose (found live on Departments/tenant 1169) - the
                // existence-only grounding check does not catch this, only a stronger mention-in-
                // prose check would. Also: no real orchestrator run has reached Completed end to end
                // with VisionQA enabled yet (2 attempts both hit unrelated infra issues - a VisionQA
                // deployment 404 and a since-unreproduced ~9min stall); proven instead via 5 clean
                // direct-agent runs (local lab, now removed). Flagged here, not silently shipped as
                // if fully proven.
                // UserId/CustomerId [ADDED 2026-09-22] - harmless to thread through unconditionally:
                // IAnalystNarrativeAgent only attaches ReadOnlySqlFetchTool when the SINGLETON agent
                // was ALSO built with a real read-only connection string (PaidReportAgentsRegistration),
                // which it is not yet - see ReadOnlySqlFetchTool's own doc comment. This wiring is
                // inert until that separate, deliberate activation step happens.
                var analystResult = await context.ScheduleTask<AnalyzeAndNarrateOutput>(typeof(AnalyzeAndNarrateActivity).Name, "1.0",
                    new AnalyzeAndNarrateInput(
                        plan, dimensions.Assertions, dimensions.Findings, freehandDimensionName,
                        freehandRowsJson!, freehandControlTotalsJson, null, null, input.Priority, input.ReqId,
                        input.UserId, input.TenantId, input.WindowStart, input.WindowEnd));
                ChargeAndCheck(analystResult.TotalTokens);
                narrative = analystResult.Narrative;
            }
            else
            {
                // [ADDED 2026-09-22] Tenant memory scope for v1 - every dimension THIS call's plan
                // actually narrates. fixed_holistic has no RequestedDimensions (redirected from an
                // Entity-alone request, per ReportTypeRouter) - uses FixedHolisticComposition's own
                // fixed real-data-backed set instead. See
                // docs/superpowers/specs/2026-09-22-tenant-memory-blob-design.md.
                var narrateDimensionNames = input.ReportType == FixedHolisticComposition.ReportType
                    ? FixedHolisticComposition.Dimensions
                    : input.RequestedDimensions;

                var narrateResult = await context.ScheduleTask<NarrateOutput>(typeof(NarrateActivity).Name, "1.0",
                    new NarrateInput(plan, dimensions.Assertions, dimensions.Findings, null, null, input.Priority, input.ReqId,
                        narrateDimensionNames, input.TenantId));
                ChargeAndCheck(narrateResult.TotalTokens);
                narrative = narrateResult.Narrative;

                for (var i = 0; i < maxReflectionIterations; i++)
                {
                    var reflection = await context.ScheduleTask<ReflectOnNarrativeOutput>(typeof(ReflectOnNarrativeActivity).Name, "1.0",
                        new ReflectOnNarrativeInput(narrative, dimensions.Assertions, dimensions.Findings, input.Priority, input.ReqId));
                    ChargeAndCheck(reflection.TotalTokens);
                    if (reflection.Result.Verdict == ReflectionVerdict.Approve)
                        break;

                    var revised = await context.ScheduleTask<NarrateOutput>(typeof(NarrateActivity).Name, "1.0",
                        new NarrateInput(plan, dimensions.Assertions, dimensions.Findings, narrative, reflection.Result.Issues, input.Priority, input.ReqId,
                            narrateDimensionNames, input.TenantId));
                    ChargeAndCheck(revised.TotalTokens);
                    narrative = revised.Narrative;
                }
            }

            SetStage(InsightsRunStage.Verifying);
            // Throws OrchestrationRefusedException on refusal - propagates out of RunTask, DTFx marks
            // the instance Failed. Nothing after this line runs on a refusal, by construction.
            await context.ScheduleTask<PublishGateOutput>(typeof(PublishGateActivity).Name, "1.0",
                new PublishGateInput(input.UserId, input.TenantId, narrative, dimensions.Assertions));

            // [DELIBERATE, SCOPED EXCEPTION - see IReportHtmlAgent.RenderAsync's locationRows doc
            // comment] Pure deserialization of already-fetched activity output, no I/O/clock/
            // randomness - safe directly in the orchestrator body, same as PartialDimensionPlaceholder
            // above. Null when Location degraded (dimensions.DimensionResults has no "Location" key).
            var locationResult = dimensions.DimensionResults.TryGetValue("Location", out var locationJson)
                ? System.Text.Json.JsonSerializer.Deserialize<DimensionResult<LocationControlTotals, LocationRow>>(locationJson)
                : null;
            var locationRows = locationResult?.Rows;

            // [ADDED 2026-09-09] Same deliberate, scoped exception as locationRows immediately
            // above - feeds InjectBacklogAgeBarActivity (node 8e below). Null when BacklogAging
            // degraded (dimensions.DimensionResults has no "BacklogAging" key) - fixed_holistic is
            // the only ReportType this dimension is ever fetched for today, so it is null for
            // every other ReportType, matching locationRows' own real behaviour for
            // dimension_selection requests that never asked for Location either.
            var backlogAgingResult = dimensions.DimensionResults.TryGetValue("BacklogAging", out var backlogAgingJson)
                ? System.Text.Json.JsonSerializer.Deserialize<DimensionResult<BacklogAgingControlTotals, BacklogAgingRow>>(backlogAgingJson)
                : null;

            // [ADDED 2026-09-10] Same deliberate, scoped extraction as backlogAgingResult above -
            // feeds InjectForwardLookActivity (node 8g). Null when ForwardRisk degraded or was not
            // fetched (fixed_holistic is the only ReportType that fetches it today). The proc
            // (sql/26) is deployed and live in prod; nothing here modifies it.
            var forwardRiskResult = dimensions.DimensionResults.TryGetValue("ForwardRisk", out var forwardRiskJson)
                ? System.Text.Json.JsonSerializer.Deserialize<DimensionResult<ForwardRiskControlTotals, ForwardRiskRow>>(forwardRiskJson)
                : null;

            // [ADDED 2026-09-10] The 5 day-window bucket counts for Tab 5's chart - also injected
            // now (the render agent was dropping the whole forward pane). Same scoped extraction.
            var forwardPipelineResult = dimensions.DimensionResults.TryGetValue("ForwardPipeline", out var forwardPipelineJson)
                ? System.Text.Json.JsonSerializer.Deserialize<DimensionResult<ForwardPipelineControlTotals, ForwardPipelineRow>>(forwardPipelineJson)
                : null;

            // [ADDED 2026-10-01] Same deliberate, scoped extraction as the dimensions above - feeds
            // EntityTilePercentageInjector (node 8i) with the real fraction behind every known
            // headline tile/card percentage. fixed_holistic is the only ReportType these are ever
            // fetched for today, same reasoning as locationRows/backlogAgingResult above.
            var licenceResult = dimensions.DimensionResults.TryGetValue("Licence", out var licenceJson)
                ? System.Text.Json.JsonSerializer.Deserialize<DimensionResult<LicenceControlTotals, LicenceRow>>(licenceJson)
                : null;
            var riskResult = dimensions.DimensionResults.TryGetValue("Risk", out var riskJson)
                ? System.Text.Json.JsonSerializer.Deserialize<DimensionResult<RiskControlTotals, RiskRow>>(riskJson)
                : null;
            var timelinessFYResult = dimensions.DimensionResults.TryGetValue("TimelinessFY", out var timelinessFYJson)
                ? System.Text.Json.JsonSerializer.Deserialize<DimensionResult<TimelinessFYControlTotals, TimelinessFYRow>>(timelinessFYJson)
                : null;
            var evidenceIntegrityResult = dimensions.DimensionResults.TryGetValue("EvidenceIntegrity", out var evidenceIntegrityJson)
                ? System.Text.Json.JsonSerializer.Deserialize<DimensionResult<EvidenceIntegrityControlTotals, EvidenceIntegrityRow>>(evidenceIntegrityJson)
                : null;

            // [ADDED 2026-10-01] Real user ask: every tile/card headline percentage gets a real
            // fraction formula, not just the Hero score (EntityScoreFormulaInjector above).
            // Tab1 Snapshot: keyed by the tile's own label text (a fixed catalog, confirmed stable
            // across two real renders). Tab2/Tab4: positional WITHIN their own named pane, never by
            // label text - see EntityTilePercentageInjector.InjectPositional's own doc comment for
            // why ("Critical overdue" became "Overdue rate", "Liability overlap" became "Personal-
            // liability overlap", "Previous comparable period" became "Comparator period", all
            // between two real renders of the exact same report).
            var entityTileFigures = new Dictionary<string, EntityTilePercentageInjector.FractionFigure>();
            IReadOnlyList<EntityTilePercentageInjector.FractionFigure?> entityPane2KpiPairFigures = [];
            IReadOnlyList<EntityTilePercentageInjector.FractionFigure?> entityPane4FybarFigures = [];
            IReadOnlyList<EntityTilePercentageInjector.FractionFigure?> entityPane4StackLegendFigures = [];
            if (input.ReportType == FixedHolisticComposition.ReportType)
            {
                if (licenceResult is not null)
                {
                    entityTileFigures["Licence · Expired"] = new(
                        "Licence Expired percentage", licenceResult.ControlTotals.TenantExpiredLicences, licenceResult.ControlTotals.ScopedLicences,
                        "Expired licences", "Licences counted");
                }
                if (locationResult is not null)
                {
                    // [FIX 2026-11-03, FOUND LIVE] Denominator was ScopedInstances (DISTINCT obligations,
                    // 2,095 on demo tenant 1899) while TenantOverduePct is computed over SumOfRows (due
                    // dates in the window, 2,104 - the Detailed Report's row count). The panel said
                    // 2,026 / 2,095 x 100 = 96.3%, which is 96.7%. Same base as the percentage now.
                    entityTileFigures["Backlog · overdue"] = new(
                        "Tenant-wide overdue percentage", locationResult.ControlTotals.OverdueInstances, locationResult.ControlTotals.SumOfRows,
                        "Overdue due dates", "Due dates counted");
                }
                TimelinessFYRow? currentFyRow = null;
                if (timelinessFYResult is not null)
                {
                    currentFyRow = timelinessFYResult.Rows.FirstOrDefault(r => r.FyBucket == "current_fy");
                    if (currentFyRow is not null)
                    {
                        entityTileFigures["Timeliness · on-time closure"] = new(
                            "Current-period on-time percentage", currentFyRow.OnTimeEvents, currentFyRow.CompletedEvents,
                            "Completed on time", "Completed events");
                    }
                }
                EvidenceIntegrityRow? hasTrailRow = null;
                if (evidenceIntegrityResult is not null)
                {
                    hasTrailRow = evidenceIntegrityResult.Rows.FirstOrDefault(r => r.TrailBucket == "has_trail");
                    if (hasTrailRow is not null)
                    {
                        entityTileFigures["Evidence · review trail"] = new(
                            "Review-trail percentage", hasTrailRow.ScheduleCount, evidenceIntegrityResult.ControlTotals.DistinctClosedSchedules,
                            "Closed schedules with a review trail", "Closed schedules");
                    }
                }

                // Tab2 (di-pane-2): Risk card's two pairs, in the FIXED order the render prompt
                // writes them (overdue-rate pair first, liability-overlap pair second) - positional
                // because the pair's own label wording is free prose, not a fixed catalog.
                if (riskResult is not null)
                {
                    var criticalRow = riskResult.Rows.FirstOrDefault(r => r.RiskLabel is not null && r.RiskLabel.StartsWith("Critical", StringComparison.OrdinalIgnoreCase));
                    if (criticalRow is not null)
                    {
                        entityPane2KpiPairFigures =
                        [
                            new("Critical overdue percentage", criticalRow.Overdue, criticalRow.Instances,
                                "Critical overdue obligations", "Critical obligations"),
                            new("Imprisonment-on-Critical percentage", criticalRow.ImprisonmentInstances, riskResult.ControlTotals.ImprisonmentInstances,
                                "Critical obligations carrying imprisonment exposure", "Obligations carrying imprisonment exposure (tenant-wide)"),
                        ];
                    }
                }

                // Tab4 (di-pane-4): Timeliness card's two fybars (current period, then previous),
                // and the Evidence card's stacklegend (with-trail, then without-trail) - both
                // positional for the same reason as Tab2 above.
                if (currentFyRow is not null && timelinessFYResult is not null)
                {
                    var previousFyRow = timelinessFYResult.Rows.FirstOrDefault(r => r.FyBucket == "previous_fy");
                    entityPane4FybarFigures =
                    [
                        new("Current-period on-time percentage", currentFyRow.OnTimeEvents, currentFyRow.CompletedEvents,
                            "Completed on time", "Completed events"),
                        previousFyRow is null ? null : new(
                            "Previous-period on-time percentage", previousFyRow.OnTimeEvents, previousFyRow.CompletedEvents,
                            "Completed on time", "Completed events"),
                    ];
                }
                if (hasTrailRow is not null && evidenceIntegrityResult is not null)
                {
                    var noTrailRow = evidenceIntegrityResult.Rows.FirstOrDefault(r => r.TrailBucket == "single_row_only");
                    entityPane4StackLegendFigures =
                    [
                        new("Review-trail percentage", hasTrailRow.ScheduleCount, evidenceIntegrityResult.ControlTotals.DistinctClosedSchedules,
                            "Closed schedules with a review trail", "Closed schedules"),
                        noTrailRow is null ? null : new(
                            "No-review-trail percentage", noTrailRow.ScheduleCount, evidenceIntegrityResult.ControlTotals.DistinctClosedSchedules,
                            "Closed schedules without a review trail", "Closed schedules"),
                    ];
                }
            }

            // [ADDED 2026-09-08] Only meaningful for DimensionSelectionComposition.ReportType - the
            // render agent's own payload only ever carried `assertions` (curated, top-5-capped
            // comparative facts), never a dimension's full per-member row set, so asking it to
            // render "a table of all real rows" for a dimension_selection report was asking for
            // data it was never actually given (see IReportHtmlAgent.RenderAsync's own doc comment
            // on this parameter - found live the same day as this fix, tenant 29, Nature). Generic
            // JSON extraction, not dimension-shape-specific: every dimension's own serialized
            // DimensionResult already carries a "Rows" property (PascalCase - FetchDimensionsActivity's
            // own plain JsonSerializer.Serialize call, no naming policy applied), pulled out here as
            // a raw JSON array string per requested dimension. Pure JSON parsing of already-fetched
            // activity output, no I/O of its own - same "safe directly in the orchestrator body"
            // reasoning as locationRows immediately above.
            IReadOnlyDictionary<string, string>? dimensionRowsJson = input.ReportType == DimensionSelectionComposition.ReportType
                ? dimensions.DimensionResults
                    .Where(kv => input.RequestedDimensions!.Contains(kv.Key))
                    .ToDictionary(
                        kv => kv.Key,
                        kv => System.Text.Json.JsonDocument.Parse(kv.Value).RootElement.GetProperty("Rows").GetRawText())
                : null;

            // [ADDED 2026-09-09] Same shape as dimensionRowsJson immediately above, one property
            // name different ("ControlTotals" instead of "Rows") - see IReportHtmlAgent.RenderAsync's
            // own doc comment on dimensionControlTotalsJson for the real gap this closes (tenant-
            // level aggregates, e.g. Departments' untagged/unassigned bucket size, exist ONLY on a
            // dimension's ControlTotals, never as a named assertion and never derivable from Rows).
            IReadOnlyDictionary<string, string>? dimensionControlTotalsJson = input.ReportType == DimensionSelectionComposition.ReportType
                ? dimensions.DimensionResults
                    .Where(kv => input.RequestedDimensions!.Contains(kv.Key))
                    .ToDictionary(
                        kv => kv.Key,
                        kv => System.Text.Json.JsonDocument.Parse(kv.Value).RootElement.GetProperty("ControlTotals").GetRawText())
                : null;

            // [ADDED 2026-10-09, FOUND LIVE] The one dimension whose rows/totals RenderHtmlActivity
            // writes into the page as #insights-data (DimensionDataInjector) - exactly the same
            // condition RenderHtmlInput.DimensionName is built from below. Kept here because the
            // tile-QA patch loop further down must strip that block before each PatchRenderActivity
            // call and put a code-written copy back afterwards, and the final guard before
            // PersistActivity must know whether rows were ever expected on this page at all.
            string? dataBlockDimension = input.ReportType == DimensionSelectionComposition.ReportType && input.RequestedDimensions is [var soleDataDimension]
                ? soleDataDimension : null;
            string? dataBlockRowsJson = dataBlockDimension is not null && dimensionRowsJson is not null && dimensionRowsJson.TryGetValue(dataBlockDimension, out var dbRows) ? dbRows : null;
            string? dataBlockTotalsJson = dataBlockDimension is not null && dimensionControlTotalsJson is not null && dimensionControlTotalsJson.TryGetValue(dataBlockDimension, out var dbTotals) ? dbTotals : null;

            SetStage(InsightsRunStage.Rendering);

            // [FIX 2026-09-07] FixedHolisticStructureGate's own doc comment (item 3) documents this
            // exact failure "found live twice": the render agent sometimes ignores the Coverage
            // pane's scaffold instruction and writes a plain summary card instead of leaving
            // `di-covgrid-root` in place - a prose-instruction miss, same failure family as its
            // item 1 (score-component count), NOT a fixed-input structural defect. Confirmed live a
            // third time on tenant 29 (two consecutive runs, identical violation). The prior
            // ScheduleWithRetry comment below claims every OrchestrationRefusedException past this
            // point is "a DETERMINISTIC refusal - same input always fails the same way" - that is
            // true for NOT_NORMALIZABLE/POST_SANITIZE_VIOLATION/GATE_REFUSED (those check the
            // document's real data/safety shape), but FALSE for FIXED_HOLISTIC_STRUCTURE_INVALID's
            // Coverage-grid check specifically: its input (the render agent's own free-form output)
            // is exactly what a fresh render attempt can plausibly change. Retrying the WHOLE
            // render-through-validate chain (not just RenderHtmlActivity, since a fresh render needs
            // fresh font/coverage injection and re-normalization too) up to maxRenderAttempts times
            // gives the render agent additional real chances to follow the scaffold before this
            // becomes a genuine refusal. Every attempt bills real tokens via ChargeAndCheck, same as
            // the narrate/compose reflection loops - this is not a free retry.
            const int maxRenderAttempts = 3;
            ValidateFixedHolisticStructureOutput? structureChecked = null;

            // [ADDED 2026-09-14, UPDATED 2026-10-07] Set from the relevant gate's own activity
            // OUTPUT (a real ScheduleTask result, safely replayable) right before throwing on a
            // real defect below - deliberately NOT read back out of the caught exception on the
            // next iteration, per the [BUG FOUND LIVE, 2026-09-07] note further down: a custom exception's own content
            // does not reliably survive a DTFx replay pass, so deriving this value from it would
            // be a real non-determinism risk. Reading it from the activity output instead is safe
            // because that is exactly what DTFx replay re-derives identically from history.
            string? previousVisualIssue = null;

            for (var renderAttempt = 1; renderAttempt <= maxRenderAttempts; renderAttempt++)
            {
                // [BUG FOUND LIVE, 2026-09-01] Render is the one call in this whole pipeline with
                // two real reasons to legitimately fail on a good input: a transient network/timeout
                // blip to the LLM provider, and a one-off malformed/truncated response
                // (MafReportHtmlAgent.RenderAsync now throws InvalidOperationException on that,
                // BEFORE returning, per its own [BUG FOUND LIVE] note - specifically so it surfaces
                // HERE, inside this retry, not one activity later where a retry can no longer reach
                // it). ScheduleWithRetry is DTFx's own durable retry primitive - durable because it
                // survives a worker crash/restart mid-retry, unlike a hand-rolled loop; "durable" is
                // also why this is safe to do in an orchestrator body at all (CLAUDE.md 6 - no real
                // I/O of its own, just re-scheduling the same activity). Handle excludes
                // OrchestrationRefusedException on purpose - RenderHtmlActivity itself never throws
                // that today; this filter is what keeps it true if that ever changes. The OUTER
                // renderAttempt loop above is the mechanism for the structure-gate retry described
                // above; this INNER ScheduleWithRetry is unchanged and still only ever sees
                // RenderHtmlActivity's own transient/malformed-response failures.
                var renderResult = await context.ScheduleWithRetry<RenderHtmlOutput>(
                    typeof(RenderHtmlActivity).Name, "1.0",
                    new RetryOptions(TimeSpan.FromSeconds(3), maxNumberOfAttempts: 3)
                    {
                        BackoffCoefficient = 2.0,
                        Handle = ex => ex is not OrchestrationRefusedException,
                    },
                    new RenderHtmlInput(plan, narrative, dimensions.Assertions, gathered.TenantName, input.ReportType, context.CurrentUtcDateTime, input.Priority, locationRows, dimensionRowsJson, dimensionControlTotalsJson,
                        DimensionName: input.ReportType == DimensionSelectionComposition.ReportType && input.RequestedDimensions is [var renderDimension] ? renderDimension : null,
                        ReqId: input.ReqId,
                        PreviousVisualIssue: previousVisualIssue,
                        Period: input.Period, WindowStart: input.WindowStart, WindowEnd: input.WindowEnd,
                        DataQualityJson: freehandDataQualityJson));
                ChargeAndCheck(renderResult.TotalTokens);

                // Design doc Sec.11.4 (Partial generation) - a fixed, non-agent-authored placeholder
                // for each dimension FetchDimensionsActivity had to skip. Pure string transform on
                // activity OUTPUT, no I/O/clock/randomness of its own - safe directly in the
                // orchestrator body (CLAUDE.md 6). Runs BEFORE Normalize/Sanitize deliberately, so
                // the placeholder markup is validated by the exact same safety pipeline as the rest
                // of the document.
                var html = PartialDimensionPlaceholder.InsertPlaceholders(renderResult.Html, dimensions.FailedDimensions);

                // Node 8a - embeds the REAL vendored Poppins font (vendor/README.md) as a self-hosted
                // @font-face, deterministically, after the LLM but before anything validates or ships
                // the document. Runs BEFORE Normalize on purpose, same reasoning as the placeholder
                // insertion above: the injected markup goes through the exact same safety pipeline as
                // everything else, not a carve-out. See PoppinsFontInjector's doc comment for why this
                // can't be the render agent's own job.
                var fonted = await context.ScheduleTask<InjectFontOutput>(typeof(InjectFontActivity).Name, "1.0", new InjectFontInput(html));

                // Node 8b - same deterministic-injection treatment as the font above. CoverageGridInjector's
                // own [BUG FOUND LIVE] note: the render agent was asked to hand-author one tile per real
                // leaf branch (up to 177 for tenant 29) and silently sampled instead of completing the
                // population while still stating the true full counts elsewhere in the same document -
                // removed from the render agent's job entirely, generated deterministically from the
                // real locationRows this orchestrator already deserialized above. No-op (returns input
                // unchanged) when the render agent's own `di-covgrid-root` placeholder is missing, or
                // when Location degraded - never forces a grid in. [FIX 2026-09-07] That "no-op when
                // missing" behaviour is exactly the gap the outer renderAttempt loop now closes: a
                // missing placeholder used to reach ValidateFixedHolisticStructureActivity and refuse
                // the whole run; now it triggers a fresh render attempt instead, up to the cap above.
                var coverageGridded = await context.ScheduleTask<InjectCoverageGridOutput>(
                    typeof(InjectCoverageGridActivity).Name, "1.0", new InjectCoverageGridInput(fonted.Html, locationRows));

                // Node 8c - same deterministic-injection treatment. CoverageCssInjector's own [BUG
                // FOUND LIVE] note: tiles rendered as unfilled outline boxes and the detail pill had
                // no colour at all because the render agent's own "declare these rules verbatim" CSS
                // silently dropped or malformed the colour declarations - this CSS is 100% static, no
                // reason to gamble on it being copied correctly every run. Inserted last inside
                // </head> so it wins any cascade conflict with whatever the render agent's own
                // <style> block still contains.
                var coverageStyled = await context.ScheduleTask<InjectCoverageCssOutput>(
                    typeof(InjectCoverageCssActivity).Name, "1.0", new InjectCoverageCssInput(coverageGridded.Html));

                // Node 8d - same deterministic-injection treatment, for the exact same reason:
                // CoverageScriptInjector's own [BUG FOUND LIVE] note documents three real ways the
                // render agent authoring this itself went wrong (DOMPurify's default script strip,
                // DOMPurify's tag-shaped-content strip, and simply omitting it on a given attempt) -
                // the script's logic never varies by tenant, only the data-* attributes on the tiles
                // it reads (now themselves deterministically injected by node 8b, immediately above).
                // No-op when no Coverage grid was rendered at all - never forces this in.
                var coverageScripted = await context.ScheduleTask<InjectCoverageScriptOutput>(
                    typeof(InjectCoverageScriptActivity).Name, "1.0", new InjectCoverageScriptInput(coverageStyled.Html));

                // Node 8e - same deterministic-injection treatment, a completely different part of
                // the document from the Coverage pieces above (Tab 2 Card 2's age-bar, not Tab 3).
                // BacklogAgeBarInjector's own [BUG FOUND LIVE] note: confirmed on two consecutive
                // real tenant-29 runs, the render agent silently fell back to the bigNumber-only
                // shape and never rendered the segmented bar, even with real bucket data available.
                // No-op when the render agent's own `di-agebar-root` placeholder is missing (or
                // BacklogAging degraded, or a real zero-overdue tenant) - never forces a bar in.
                var agebarred = await context.ScheduleTask<InjectBacklogAgeBarOutput>(
                    typeof(InjectBacklogAgeBarActivity).Name, "1.0",
                    new InjectBacklogAgeBarInput(coverageScripted.Html, backlogAgingResult?.Rows, backlogAgingResult?.ControlTotals));

                // Node 8f - same deterministic-injection treatment as node 8c, for the piece node 8e
                // just injected. BacklogAgeBarCssInjector's own [BUG FOUND LIVE] note: the age-bar's
                // markup was already deterministic (node 8e), but its CSS was never declared anywhere
                // - not in the render agent's prompt, not by any injector - so it rendered with real
                // bucket counts and real widths but zero colour and no bar chrome. No-op when node 8e
                // injected nothing (blocked/degraded/zero-overdue this run).
                var agebarStyled = await context.ScheduleTask<InjectBacklogAgeBarCssOutput>(
                    typeof(InjectBacklogAgeBarCssActivity).Name, "1.0", new InjectBacklogAgeBarCssInput(agebarred.Html));

                // Node 8g - renders the WHOLE Tab 5 pane body: the `.di-kpi--fwd` card, the "N due
                // in the next 90 days" figure + carried_forward / clean_at_risk / healthy segment
                // breakdown (from ForwardRisk's control totals, sql/26, reconciled by the proc),
                // AND the 5 day-window bucket chart (from ForwardPipeline's rows, sql/24). None of
                // those are typed assertions, so none can round-trip through the render agent's
                // assertion-only payload - same deterministic-injection reason as the Coverage pane
                // and the age-bar above. [WIDENED 2026-09-10] Was just the segment breakdown; the
                // render agent kept dropping the rest of the pane. No-op when the `di-forward-root`
                // placeholder is missing; head-only pane when both sources degraded/empty.
                var forwarded = await context.ScheduleTask<InjectForwardLookOutput>(
                    typeof(InjectForwardLookActivity).Name, "1.0",
                    new InjectForwardLookInput(
                        agebarStyled.Html,
                        forwardRiskResult?.ControlTotals,
                        forwardPipelineResult?.ControlTotals,
                        forwardPipelineResult?.Rows));

                // Node 8h - the CSS for the Tab 5 card ForwardLookActivity just injected. The
                // render agent stopped emitting the Tab 5 style block once it only authors the
                // shell, so the injected `.di-fwd` chart had no height and its axis ran together.
                // Injected markup needs injected CSS. No-op when no forward card rendered.
                var forwardStyled = await context.ScheduleTask<InjectForwardLookCssOutput>(
                    typeof(InjectForwardLookCssActivity).Name, "1.0", new InjectForwardLookCssInput(forwarded.Html));

                // Node 8i - [ADDED 2026-09-30, TRIAL, Licence only] deterministic "How your numbers
                // are worked out" hover-link strip, one entry per known Licence figure. NOT the
                // render agent's job: two real prompt-only attempts (attach an "i" to a `.kpi` tile,
                // then wrap the number inline in its own prose) were tried across 3 real tenant-1285
                // renders and NONE of the 3 produced the markup - even the outer page's own container
                // class varied run to run ("report-stack"/"report"/"sections"), so there was no
                // reliable anchor a free-text instruction could count on. Same lesson as every other
                // Inject*Activity above: a mechanical, exact-shape requirement is not something to
                // gamble on prose generation getting right - build it from the real, already-
                // reconciled totals instead (numberFormulaFigures, built once above). No-op for every
                // dimension other than Licence (NumberFormulaInjector.Inject returns html unchanged
                // when Figures is empty) - narrow trial scope on purpose.
                var numberFormulaed = await context.ScheduleTask<InjectNumberFormulaOutput>(
                    typeof(InjectNumberFormulaActivity).Name, "1.0",
                    new InjectNumberFormulaInput(
                        forwardStyled.Html, numberFormulaFigures, entityCompositeScore, entityScoreComponents, entityTileFigures,
                        entityPane2KpiPairFigures, entityPane4FybarFigures, entityPane4StackLegendFigures));

                // Structural invariant gate (CLAUDE.md Sec.11), not cosmetic QA - throws
                // OrchestrationRefusedException on the actual persisted HTML if the score-component
                // count or a blocked-tab badge is wrong (FixedHolisticStructureGate's own doc comment
                // names the two live bugs this closes). Runs BEFORE PlaywrightQa deliberately: unlike
                // PlaywrightQa's advisory-only result, a violation here must refuse publish, not just
                // get logged for later.
                //
                // [BUG FOUND LIVE, 2026-09-07] The catch below used to filter on
                // the refusal exception's own ReasonCode - that
                // NEVER matched. DurableTask.Core's plain `ScheduleTask<T>` (unlike ScheduleWithRetry,
                // whose own `Handle` callback DOES receive the original exception) rethrows activity
                // failures as `TaskFailedException` once replayed from persisted history - which
                // happens on every orchestrator replay pass, confirmed live via this exact bug: the
                // custom `OrchestrationRefusedException` type, and with it `ReasonCode`/
                // `InternalDiagnostics`, never survives that boundary, so the filtered catch silently
                // never fired and every run still failed after exactly one render attempt despite this
                // loop's cap being 3. Catching plain `Exception` instead - scoped to ONLY this one
                // ScheduleTask call, so any exception escaping it is by construction this activity's
                // own refusal, without needing to identify its original type - fixes this without
                // depending on anything DTFx does or does not preserve across replay.
                try
                {
                    // [MOVED INSIDE THE TRY, 2026-09-15] Normalize/Sanitize/re-Normalize used to run
                    // BEFORE this try block, so a NOT_NORMALIZABLE refusal (ReportEmitNormalizer
                    // rejecting the render agent's raw output - e.g. a truncated document, confirmed
                    // live on dimension_selection:Users/Minda: the model's own generation stopping
                    // mid-document with a real content-refusal string instead of finishing the HTML)
                    // propagated immediately and failed the WHOLE run on the very first bad
                    // generation - zero retries, unlike every gate below it which already gets up to
                    // maxRenderAttempts tries. Same "a fresh render attempt can plausibly fix this"
                    // reasoning as the structure/vision gates already documented on this loop - a
                    // truncated/malformed render is exactly the kind of per-call sampling miss a
                    // retry exists for, not a defect in the fixed input.
                    // [ADDED 2026-09-27] Fabricated-number gate (CLAUDE.md non-negotiables #2/#5):
                    // RenderHtmlActivity lists every number the model typed that does not trace to
                    // the real rows / totals / assertions / verified narrative. Same retry mechanism
                    // as the vision gate below - the feedback goes into the next render attempt; on
                    // the last attempt the refusal propagates and the report is refused, never
                    // published with a number nobody can trace. Read from the activity OUTPUT (safe
                    // on replay); a run recorded before this field existed replays with null and
                    // takes exactly its old path, so no orchestrator version bump.
                    if (renderResult.UntracedNumbers is { Count: > 0 } untraced)
                    {
                        previousVisualIssue =
                            $"these numbers on the page do not come from the data: {string.Join(", ", untraced)}. " +
                            "Every number you type must be a value from dimension_rows, dimension_control_totals, the assertions or the narrative, " +
                            "or a plain share, gap, sum or count of them. If you cannot trace a number, leave it out, or let the page script compute it from #insights-data.";
                        throw new OrchestrationRefusedException(
                            "UNTRACEABLE_NUMBERS",
                            "We couldn't generate this report to our accuracy standard. Our team has been notified.",
                            internalDiagnostics: [$"Render attempt {renderAttempt}: numbers not traceable to the data: {string.Join(", ", untraced)}"]);
                    }

                    var normalized = await context.ScheduleTask<NormalizeOutput>(typeof(NormalizeActivity).Name, "1.0", new NormalizeInput(numberFormulaed.Html));
                    var sanitized = await context.ScheduleTask<SanitizeOutput>(typeof(SanitizeActivity).Name, "1.0", new SanitizeInput(normalized.Html));
                    // Second normalize call: the loop-closing re-check (item 13, already built and tested) -
                    // catches DOMPurify's own serialization side effects, e.g. the DOCTYPE-drop bug.
                    var reNormalized = await context.ScheduleTask<NormalizeOutput>(typeof(NormalizeActivity).Name, "1.0", new NormalizeInput(sanitized.Html));

                    structureChecked = await context.ScheduleTask<ValidateFixedHolisticStructureOutput>(
                        typeof(ValidateFixedHolisticStructureActivity).Name, "1.0", new ValidateFixedHolisticStructureInput(reNormalized.Html, input.ReportType));

                    // [ADDED 2026-09-28] Layout gate (LayoutCollisionChecker, run inside the structure
                    // step on the FINAL page): overlapping labels, text under icons, text spilling out
                    // of its tile or cut off - found live on real Act/Location reports. Same retry
                    // mechanism as the number and vision gates, the labels named in the feedback. It is
                    // cosmetic, so on the LAST attempt the report ships anyway (the issues are logged by
                    // the activity) instead of refusing a report whose numbers are correct. Read from
                    // the activity OUTPUT (replay-safe); older recorded outputs have no LayoutIssues and
                    // take their old path, so no orchestrator version bump.
                    if (structureChecked.LayoutIssues is { Count: > 0 } layoutIssues && renderAttempt < maxRenderAttempts)
                    {
                        previousVisualIssue =
                            $"some text on the page cannot be read cleanly: {string.Join("; ", layoutIssues)}. " +
                            "Follow section 15: shorten long labels with an ellipsis (full name on hover), keep all text inside its own tile/bar/card, " +
                            "put no text inside tiles too small for it, keep text clear of icons, and never let two labels overlap or be cut off.";
                        throw new OrchestrationRefusedException(
                            "LAYOUT_OVERLAP",
                            "We couldn't generate this report to our accuracy standard. Our team has been notified.",
                            internalDiagnostics: [$"Render attempt {renderAttempt}: layout issues: {string.Join(" | ", layoutIssues)}"]);
                    }

                    // [REMOVED 2026-09-23, bump 3.8 -> 3.9] ValidateUserDimensionStructureActivity/
                    // UserDimensionStructureGate enforced Sambram's FIXED Users template shape (4
                    // named tabs, a donut, a role strip, a lens toggle) - real gate-worthy while
                    // Users had a fixed template to enforce. Users joined FreehandDimensions.Names
                    // this same day (see that class's own doc comment): the render agent now decides
                    // structure per tenant, same as every other freehand dimension, none of which
                    // has - or needs - its own bespoke structure gate. Keeping this gate would have
                    // refused every real freehand Users render on sight, since none of those five
                    // fixed invariants describe agent-decided markup. Deleted along with its class
                    // (UserDimensionStructureGate.cs), its activity (ValidateUserDimensionStructure
                    // Activity.cs) and their tests - dead code for every real dimension now.

                    // [REMOVED 2026-10-07, bump 4.6 -> 4.7] The whole-page VisionQaActivity gate
                    // (its own retry-the-whole-render VISUAL_DEFECT_DETECTED check) is gone - user
                    // decision: InteractiveTileQaActivity's tile-by-tile check (below, after this
                    // loop) supersedes it. A single whole-page screenshot review was both coarser
                    // (one verdict for the entire page) and, in practice, less reliable than the
                    // tile-by-tile mechanism - a real lab run against a live report found genuine
                    // defects (a broken pagination counter, inert hover/scroll controls) that this
                    // gate's own whole-page framing was never positioned to catch. VisionQaActivity.cs/
                    // MafVisionQaAgent/IVisionQaAgent are deliberately left in place (not deleted) -
                    // only this call site is removed; see InsightsReportOrchestrator's own changelog.

                    break;
                }
                catch (Exception) when (renderAttempt < maxRenderAttempts)
                {
                    // Re-render-able per this loop's own doc comment above - fall through to the next
                    // iteration for a fresh render attempt rather than refusing the whole run on what
                    // is really a per-call sampling miss, not a fixed-input defect. On the LAST attempt
                    // the `when` guard above is false, so the exception is NOT caught here at all and
                    // propagates normally - same terminal behaviour as before this loop existed.
                }
            }

            // Unreachable with structureChecked null: the loop above either breaks with a value, or
            // its last iteration's catch guard (renderAttempt < maxRenderAttempts) is false, so the
            // exception on that final attempt propagates out of the loop instead of being caught.
            var finalStructureChecked = structureChecked!;

            // Advisory only - result intentionally unused for any branching decision (spec/CLAUDE.md
            // [TRAP]: Playwright is cosmetic QA, never a security control). Item 17 (cost/observability,
            // not this slice) is where this result gets logged/alerted on instead of discarded.
            _ = await context.ScheduleTask<PlaywrightQaOutput>(typeof(PlaywrightQaActivity).Name, "1.0", new PlaywrightQaInput(finalStructureChecked.Html));

            // [ADDED 2026-10-07] Design spec Section 4's patch loop. Runs on every report, after
            // both the structure gate and the vision gate (when enabled) have already passed - see
            // this file's own "Where this sits in the real pipeline" discussion above each gate.
            var tileQaResult = await context.ScheduleTask<InteractiveTileQaOutput>(
                typeof(InteractiveTileQaActivity).Name, "1.0", new InteractiveTileQaInput(finalStructureChecked.Html));

            // [CHANGED 2026-10-09] The checker's vision tokens were billed but never counted. Charged
            // WITHOUT refusing: a QA-stage overage must never refuse a report that already passed every
            // deterministic gate above (unlike the compose/narrate/render calls, which still refuse).
            runTotalTokens += tileQaResult.TotalTokens;
            var baselinePageErrors = new HashSet<string>(tileQaResult.PageErrors ?? [], StringComparer.Ordinal);
            IReadOnlyList<TileFinding> openFindings = tileQaResult.Findings;
            var patchAttempts = 0;
            var patchesApplied = 0;

            // [CHANGED 2026-10-09] Every new branch below keys on a trailing-optional output field whose
            // null value reproduces the 4.8 path exactly (PatchDisabled, Outcome, PatchedCardOrdinals,
            // PageErrors, TotalTokens all deserialize as null/0 from a history recorded before they
            // existed), so this is replay-safe without a version bump. The patch loop itself is now
            // best-effort in every direction: a failed, rejected, unchanged or over-budget attempt STOPS
            // the loop and ships the last good page; it can never make the page worse, refuse the run,
            // or spend more than maxPatchAttempts calls. Scoped patching, the integrity gate and the
            // element sampling live in the activities (PatchRenderActivity / InteractiveTileQaActivity).
            if (tileQaResult.Findings.Count > 0 && tileQaResult.PatchDisabled != true)
            {
                const int maxPatchAttempts = 3;
                var currentHtml = finalStructureChecked.Html;
                var remainingFindings = tileQaResult.Findings;

                for (var patchAttempt = 1; patchAttempt <= maxPatchAttempts && remainingFindings.Count > 0; patchAttempt++)
                {
                    patchAttempts++;
                    // [ADDED 2026-10-08, FOUND LIVE] Strip the self-hosted font block before
                    // handing the document to the patch LLM call, and re-inject a guaranteed-
                    // correct copy right after - a real Motul BacklogAging report shipped with its
                    // font silently broken (2 of 3 weight blocks dropped, the third corrupted one
                    // character short of the real file) because this call was asking the LLM to
                    // faithfully reproduce ~30KB of opaque base64 glyph data in its own output
                    // while "preserving everything else". See PoppinsFontInjector.Strip's own doc
                    // comment. The LLM now never sees that block at all.
                    //
                    // [ADDED 2026-10-09, FOUND LIVE] The SAME treatment for the #insights-data block
                    // (DimensionDataInjector) - the real rows/totals every chart on a single-dimension
                    // page draws from. Three real tenant-1271 reports (Users, Act, Licence) shipped
                    // with "rows":[] after this loop: the LLM collapsed tens of KB of row JSON it was
                    // asked to reproduce "byte-for-byte", every ROWS-driven tile rendered empty, and
                    // nothing downstream noticed. The block is stripped before the call and a
                    // code-written copy is put straight back on the patched output (a pure string
                    // transform, same determinism treatment as PoppinsFontInjector.Strip here) -
                    // before Normalize/Sanitize, the same position it holds on the initial render
                    // path inside RenderHtmlActivity. Inject also removes any copy the model wrote,
                    // so a hallucinated block can never survive either.
                    var strippedForPatch = DimensionDataInjector.Strip(PoppinsFontInjector.Strip(currentHtml));
                    var patchResult = await context.ScheduleTask<PatchRenderOutput>(
                        typeof(PatchRenderActivity).Name, "1.0", new PatchRenderInput(strippedForPatch, remainingFindings));

                    // [CHANGED 2026-10-09] Charge, then STOP if over the ceiling - never refuse here.
                    // The report is already good; the only thing a budget overage inside the patch
                    // loop may cost is further patching. (Replay-safe: the old ChargeAndCheck path
                    // ended the run in BUDGET_EXCEEDED, so no in-flight history continues past it.)
                    runTotalTokens += patchResult.TotalTokens;
                    if (runTotalTokens > perRunTokenCeiling) break;

                    // [ADDED 2026-10-09] Outcome null = a whole-document patch recorded by 4.8 (treated
                    // as "patched", the only outcome that path had). Anything else but "patched" means
                    // the activity kept the input page untouched - nothing to re-verify, stop.
                    if (patchResult.Outcome is not null && patchResult.Outcome != "patched") break;

                    var patchedWithData = dataBlockDimension is not null && dataBlockRowsJson is not null
                        ? DimensionDataInjector.Inject(patchResult.Html, dataBlockDimension, dataBlockRowsJson, dataBlockTotalsJson)
                        : patchResult.Html;

                    // [CHANGED 2026-10-09] The in-loop font/normalize/sanitize chain used to propagate
                    // a failure (a Normalize refusal of the PATCHED page, a transient activity error)
                    // out of the loop and fail a run whose pre-patch page was already approved. Now:
                    // revert to the last good page and stop patching. Replay-safe for the same reason
                    // as the budget stop above - the old outcome on this path was terminal.
                    string candidateHtml;
                    try
                    {
                        var refonted = await context.ScheduleTask<InjectFontOutput>(typeof(InjectFontActivity).Name, "1.0", new InjectFontInput(patchedWithData));
                        var patchNormalized = await context.ScheduleTask<NormalizeOutput>(typeof(NormalizeActivity).Name, "1.0", new NormalizeInput(refonted.Html));
                        var patchSanitized = await context.ScheduleTask<SanitizeOutput>(typeof(SanitizeActivity).Name, "1.0", new SanitizeInput(patchNormalized.Html));
                        candidateHtml = patchSanitized.Html;
                    }
                    catch (Exception)
                    {
                        break;
                    }

                    // Re-verify only the cards that were patched when the activity says which (scoped
                    // patching); a legacy whole-document patch (null) re-checks the whole page as 4.8 did.
                    var reverified = await context.ScheduleTask<InteractiveTileQaOutput>(
                        typeof(InteractiveTileQaActivity).Name, "1.0", new InteractiveTileQaInput(candidateHtml, patchResult.PatchedCardOrdinals));
                    runTotalTokens += reverified.TotalTokens;

                    // [ADDED 2026-10-09, FOUND LIVE] A patch that introduces an uncaught page error (a
                    // real Act report lost its #timeline container and threw on load) is reverted:
                    // currentHtml stays at the last good page and the loop stops.
                    if (reverified.PageErrors is { Count: > 0 } pageErrors && pageErrors.Any(e => !baselinePageErrors.Contains(e)))
                        break;

                    currentHtml = candidateHtml;
                    patchesApplied++;
                    remainingFindings = patchResult.PatchedCardOrdinals is null
                        ? reverified.Findings
                        : MergeOpenFindings(remainingFindings, patchResult.PatchedCardOrdinals, reverified.Findings);

                    if (remainingFindings.Count == 0) break;

                    // [CHANGED 2026-10-08, user decision] Any finding still standing after
                    // maxPatchAttempts - Cosmetic OR Functional - ships with the last patched HTML,
                    // same posture LAYOUT_OVERLAP's own last-attempt exception already used for
                    // Cosmetic alone. Previously a surviving Functional finding refused the whole
                    // run under INTERACTIVE_ELEMENT_BROKEN; changed after a real false-positive
                    // incident (InteractiveTileChecker tagging decorative content inside closed help
                    // panels as testable, refusing real customer reports outright for something that
                    // was never actually broken). A refused report delivers nothing; a shipped report
                    // with one stale tile still delivers everything else correctly - judged the
                    // better failure mode. InteractiveTileQaActivity's own LogWarning on this final
                    // re-verification call already records the finding for ops to review - nothing
                    // further to do here.
                }

                openFindings = remainingFindings;
                finalStructureChecked = finalStructureChecked with { Html = currentHtml };
            }

            // [ADDED 2026-10-09] What this stage concluded, carried to PersistActivity (one structured
            // warning with the ReportId) and echoed on the orchestration's terminal Output so the task
            // hub row says it - no schema change. Pure bookkeeping over values already in hand.
            var tileQaSummary = new TileQaSummary(
                Outcome: TileQaOutcome(
                    tileQaResult.Disabled == true, tileQaResult.Findings.Count, openFindings.Count, tileQaResult.PatchDisabled == true),
                OpenFunctional: openFindings.Count(f => f.Severity == TileFindingSeverity.Functional),
                OpenCosmetic: openFindings.Count(f => f.Severity == TileFindingSeverity.Cosmetic),
                PatchAttempts: patchAttempts,
                PatchesApplied: patchesApplied,
                CheckerTruncated: tileQaResult.Truncated == true);

            // [ADDED 2026-10-09, FOUND LIVE] Last deterministic gate before anything is persisted:
            // if this page was given real rows (a non-empty rows array for its one dimension) and
            // the page about to ship no longer carries them - block missing, unparsable, or
            // "rows":[] - refuse. Three real reports shipped exactly like that and were marked
            // complete with every chart blank; a refused report is a good outcome, a complete one
            // with empty charts is not (CLAUDE.md Sec. 2, rule 2). Pure string/JSON check, no I/O.
            if (DimensionDataInjector.RowsLost(finalStructureChecked.Html, dataBlockRowsJson))
            {
                throw new OrchestrationRefusedException(
                    "DATA_BLOCK_LOST",
                    $"The {dataBlockDimension} report lost its #insights-data rows between render and persistence - every row-driven chart would ship empty. Refusing to publish.",
                    [$"dimension={dataBlockDimension}", $"expectedRowsJsonLength={dataBlockRowsJson!.Length}"]);
            }

            SetStage(InsightsRunStage.Complete, final: true);
            var persistResult = await context.ScheduleTask<PersistOutput>(typeof(PersistActivity).Name, "1.0",
                new PersistInput(finalStructureChecked.Html, input.TenantId, input.ReportType, input.Period, input.Scope.ToDescriptor(), input.UserId, input.RequestedDimensions,
                    TileQa: tileQaSummary));

            // [ADDED 2026-09-26] Node 12b - the freehand single-dimension path (the only shape with
            // a real CompositionPlan + Assertions/Findings for one dimension). Fails soft, always
            // (see BuildReasoningTraceActivity's own doc comment) - never allowed to affect what
            // this method returns. LIVE on a normally-configured host (real
            // IReasoningExplainerAgent/IReasoningTraceStore - see this class's own Version history
            // comment above), not merely wired-but-inert.
            //
            // [WIDENED 2026-10-01, version bump 4.4 -> 4.5] Also fires for fixed_holistic (Entity) -
            // that report has no single CompositionPlan/Assertions-for-one-dimension shape (it spans
            // up to 15 real dimensions), so it is given `dimensions.DimensionResults` wholesale
            // (AllDimensionDataJson) instead of one dimension's rows/control-totals; DimensionName
            // is "Entity" (matches ReportTypeRouter's own redirect naming), and the required
            // DimensionRowsJson parameter gets a harmless "[]" placeholder - see
            // ReasoningExplainerAgent's own doc comment on why AllDimensionDataJson, when present,
            // replaces it in the payload the explainer agent actually receives.
            var isEntityFixedHolistic = input.ReportType == FixedHolisticComposition.ReportType;
            if ((freehandDimensionName is not null || isEntityFixedHolistic) && Guid.TryParse(persistResult.ReportId, out var reportGuid))
            {
                // [FIX 2026-09-27] The explainer's tokens were billed but never counted in the tenant's
                // recorded usage. Added straight to the total, NOT via ChargeAndCheck: the report is
                // already persisted, so going over the per-run ceiling here must never refuse it.
                // Replay-safe: an older recorded output has no TotalTokens and adds 0.
                var trace = await context.ScheduleTask<BuildReasoningTraceOutput>(typeof(BuildReasoningTraceActivity).Name, "1.0",
                    new BuildReasoningTraceInput(
                        reportGuid, input.TenantId, input.ReportType, persistResult.GeneratedAtUtc,
                        freehandDimensionName ?? "Entity", plan, dimensions.Assertions, dimensions.Findings,
                        freehandRowsJson ?? "[]", freehandControlTotalsJson, freehandDataQualityJson,
                        // [ADDED 2026-09-27] Same ScheduleTask call, same position - one extra
                        // trailing optional input field, so an in-flight 4.3 run replays unchanged.
                        // Deliberately NO version bump: a bump strands every in-flight run on
                        // deploy (seen live 2026-09-27, a Users run stuck on v4.1), and a
                        // payload-only change never needed one.
                        ReportHtml: finalStructureChecked.Html,
                        UserId: input.UserId, WindowStart: input.WindowStart, WindowEnd: input.WindowEnd,
                        AllDimensionDataJson: isEntityFixedHolistic ? dimensions.DimensionResults : null));
                runTotalTokens += trace?.TotalTokens ?? 0;
            }

            // [CHANGED 2026-10-09] Terminal Output now also says what tile QA concluded (trailing
            // optional on PersistOutput; DurableTaskRunStatusReader reads only ReportId, unaffected).
            return persistResult with { TileQa = tileQaSummary };
        }
        finally
        {
            // Design doc Sec.12.3: record ACTUAL spend on every exit path - full success, a
            // publish-gate refusal, or any other exception mid-run all represent real tokens
            // already billed by the provider, which must count against the tenant's monthly
            // ceiling regardless of whether a report ultimately shipped.
            //
            // RunId is RECOMPUTED here via InsightsRunId.For - the exact same pure function
            // DurableTaskRunEnqueuer used to derive the DTFx instance id at enqueue time - rather
            // than read from context.OrchestrationInstance.InstanceId. Two reasons: (1) that
            // property is not virtual, so a Mock<OrchestrationContext> cannot stub it, which would
            // make this activity's input untestable against InsightsReportOrchestratorTests'
            // established pattern; (2) InsightsRunId.For is a pure function of fields already on
            // `input`, so recomputing it here is exactly as safe as PartialDimensionPlaceholder's
            // call above (CLAUDE.md 6) and produces an IDENTICAL value by construction.
            await context.ScheduleTask<RecordTenantTokenUsageOutput>(typeof(RecordTenantTokenUsageActivity).Name, "1.0",
                new RecordTenantTokenUsageInput(
                    input.TenantId, InsightsRunId.For(input.TenantId, input.Scope.ToDescriptor(), input.ReportType, input.Period), runTotalTokens));
        }
    }

    public override string GetStatus() =>
        System.Text.Json.JsonSerializer.Serialize(new { stage = _stage.ToContractName(), stagesComplete = _stagesComplete, stagesTotal = StagesTotal });

    private void SetStage(InsightsRunStage stage, bool final = false)
    {
        _stage = stage;
        _stagesComplete = final ? StagesTotal : _stagesComplete + 1;
    }

    /// <summary>
    /// The short display name 05_report_html_fixed_holistic_v3.md's own "Hero + score components"
    /// section instructs the render agent to write into `.di-comp__name` for each real score
    /// component - must match that prompt's own humanisation table exactly (it is what actually
    /// ends up in the rendered HTML this method's caller later searches for). Domain-kpi keys are
    /// CompositeScoreCalculator's own literals (see that class - "evidence_integrity", not "evidence").
    /// </summary>
    private static string HumanizeScoreComponentName(string domainKpi) => domainKpi switch
    {
        "risk_weighted" => "Risk",
        "licence" => "Licence",
        "coverage" => "Coverage",
        "overdue_backlog" => "Overdue",
        "people_continuity" => "People",
        "timeliness" => "Timeliness",
        "evidence_integrity" => "Evidence",
        _ => domainKpi,
    };

    /// <summary>The hub row's one-word tile QA result. Pure - no I/O, clock or scheduling, so it is replay-safe.</summary>
    internal static string TileQaOutcome(bool disabled, int findings, int openFindings, bool patchDisabled)
    {
        if (disabled) return "disabled";
        if (findings == 0) return "clean";
        if (openFindings == 0) return "patched";
        return patchDisabled ? "patching_disabled" : "shipped_with_open_findings";
    }
}
