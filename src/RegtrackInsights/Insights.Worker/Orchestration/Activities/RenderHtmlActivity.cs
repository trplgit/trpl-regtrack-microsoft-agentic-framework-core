using DurableTask.Core;
using Insights.Agents;
using Insights.Data;
using Insights.Domain;

namespace Insights.Worker.Orchestration.Activities;

public sealed record RenderHtmlInput(
    CompositionPlan Plan, NarrativeResult Narrative, IReadOnlyList<Assertion> Assertions, string TenantName, string ReportType, DateTime GeneratedAt,
    LlmCallPriority Priority = LlmCallPriority.Interactive,
    IReadOnlyList<LocationRow>? LocationRows = null,
    IReadOnlyDictionary<string, string>? DimensionRowsJson = null,
    IReadOnlyDictionary<string, string>? DimensionControlTotalsJson = null,
    // [ADDED 2026-09-14] The requested dimension name for a single-dimension dimension_selection
    // request - null for every other case. Previously the specific-agent key was derived from
    // Plan.Blocks[0].Block, which only ever worked because DimensionSelectionComposition.Build
    // happened to produce exactly one block named after the dimension. That coupling breaks for a
    // freehand-composed plan (ComposeFreehandDimensionActivity can genuinely produce several named
    // blocks - hero + supporting sections, the agent's own judgement call), so the specific key is
    // now driven directly by which dimension was requested, never by how many blocks composition
    // decided to produce.
    string? DimensionName = null,
    string? ReqId = null,
    // [ADDED 2026-09-14] Set only when this attempt is a retry triggered by VisionQaActivity
    // finding a real visual defect in the PREVIOUS attempt - see IReportHtmlAgent.RenderAsync's
    // own doc comment on this same field.
    string? PreviousVisualIssue = null,
    // [ADDED 2026-09-27] The report period, for the header's "Last 30 days · 29 Aug – 27 Sep 2026"
    // line (ReportPeriodContext.Describe). Trailing optional fields - replay-safe.
    string? Period = null,
    DateTime? WindowStart = null,
    DateTime? WindowEnd = null,
    // [ADDED 2026-09-28] The dimension's data_quality notes (JSON array, SQL-written). Their
    // numbers count as data for the fabricated-number check - see RunAsync. Trailing optional.
    string? DataQualityJson = null);
public sealed record RenderHtmlOutput(
    string Html, long TotalTokens,
    // [ADDED 2026-09-27] Numbers the model typed into the page that do not trace to the real data
    // (ReportNumberTracer) - single-dimension reports only, null otherwise. A trailing optional
    // field: a run recorded before this existed replays with null, i.e. exactly its old path.
    IReadOnlyList<string>? UntracedNumbers = null);

/// <summary>
/// Node 7, runs AFTER the publish gate (spec 3) - no point rendering a refused narrative.
///
/// [REMOVED 2026-09-01, REINTRODUCED 2026-09-08] Briefly took two agents (plain + fixed-holistic)
/// and picked between them by input.ReportType - the plain "compliance_health"/05_report_html.md
/// render path (no fixed tabs, composition-agent-decided structure) was removed the same session
/// it was added alongside, leaving one agent for a while. Two-agent selection is back for a
/// genuinely different reason this time: DimensionSelectionComposition.ReportType
/// ("dimension_selection") needs a render prompt with NO fixed 6-tab hero (a 1-3 dimension
/// selection cannot be forced into a template built assuming all fourteen are present - Coverage
/// fixed at pane 3, etc.), so it gets its own agent/prompt
/// (05_report_html_dimension_selection.md) - see PaidReportAgentsRegistration.cs. Keyed by
/// ReportType via a plain dictionary rather than .NET's keyed-DI attributes, to stay explicit and
/// avoid depending on a framework feature this codebase had not already exercised anywhere else.
/// Composition (ComposeActivity et al.) still branches on ReportType in InsightsReportOrchestrator,
/// unchanged by this - if "compliance_health" is ever actually requested, dynamic LLM composition
/// still runs, then renders through whichever agent htmlAgentsByReportType has registered for that
/// key today (fixed_holistic's), which still expects FixedHolisticComposition's exact 6-block plan
/// and will not match a dynamically-composed one - same pre-existing gap, not addressed here.
/// </summary>
/// <summary>
/// [TRIED AND REVERTED, 2026-09-11] Briefly grew a third lookup tier for a "dimension_selection
/// request combined with Entity" case (Entity's block rendered as a nested fixed_holistic
/// mini-dashboard inside a multi-section document) - reverted the same day per product direction:
/// a real "Generate" click naming several dimensions now produces one INDEPENDENT report PER
/// dimension (RunEndpoints.cs fans out before enqueueing), so this activity never sees a
/// multi-dimension dimension_selection plan from production again - every real
/// "dimension_selection" Plan.Blocks.Count is 0 or 1. The single-dimension specific-key lookup
/// below already covers Entity-alone (which the orchestrator's own Entity-ALONE redirect turns
/// into a plain "fixed_holistic" request before this activity ever runs).
/// </summary>
public sealed class RenderHtmlActivity(IReadOnlyDictionary<string, IReportHtmlAgent> htmlAgentsByReportType, IAgentReasoningRecorder? reasoningRecorder = null)
    : AsyncTaskActivity<RenderHtmlInput, RenderHtmlOutput>
{
    protected override Task<RenderHtmlOutput> ExecuteAsync(TaskContext context, RenderHtmlInput input) =>
        RunAsync(input, context.OrchestrationInstance.InstanceId);

    internal async Task<RenderHtmlOutput> RunAsync(RenderHtmlInput input, string? runId = null)
    {
        // Design spec (docs/superpowers/specs/2026-09-09-per-dimension-render-template-design.md
        // Sec.4.1) - a single-dimension request tries a dimension-specific key first
        // ("{ReportType}:{DimensionName}"), falling back to the plain ReportType key when no
        // dimension-specific template is registered yet. Keyed off input.DimensionName (the
        // requested dimension), not the plan's own block shape - see RenderHtmlInput's own doc
        // comment on why that coupling was removed.
        var specificKey = input.DimensionName is not null ? $"{input.ReportType}:{input.DimensionName}" : null;

        if ((specificKey is null || !htmlAgentsByReportType.TryGetValue(specificKey, out var htmlAgent))
            && !htmlAgentsByReportType.TryGetValue(input.ReportType, out htmlAgent))
        {
            throw new InvalidOperationException(
                $"No render agent registered for ReportType '{input.ReportType}'. Registered: {string.Join(", ", htmlAgentsByReportType.Keys)}.");
        }

        using var _priority = LlmCallPriorityContext.Push(input.Priority);
        using var _session = LangfuseSessionContext.Push(input.ReqId ?? runId);
        string? periodTotalsJson = null;
        if (input.DimensionName is not null)
            input.DimensionControlTotalsJson?.TryGetValue(input.DimensionName, out periodTotalsJson);
        using var _period = ReportPeriodContext.Push(
            ReportPeriodContext.WithComplianceTypes(input.DimensionName,
                ReportPeriodContext.DescribeNext90Days(input.DimensionName, periodTotalsJson)
                ?? ReportPeriodContext.DescribeFor(input.DimensionName, input.Period, input.WindowStart, input.WindowEnd)
                ?? ReportPeriodContext.DescribeFyToDate(input.DimensionName, input.WindowStart, input.WindowEnd, periodTotalsJson)));
        var result = await htmlAgent.RenderAsync(
            input.Plan, input.Narrative, input.Assertions, input.TenantName, input.ReportType, input.GeneratedAt,
            input.LocationRows, input.DimensionRowsJson, input.DimensionControlTotalsJson, input.PreviousVisualIssue, CancellationToken.None);

        if (runId is not null)
        {
            try
            {
                await (reasoningRecorder ?? IAgentReasoningRecorder.Null).RecordAsync(runId, "render_html", result.ReasoningSummary);
            }
            catch
            {
                // Reasoning capture is not worth a response.
            }
        }

        // [ADDED 2026-09-27] Real rows written by code, not re-typed by the model - see
        // DimensionDataInjector. Single-dimension reports only; fixed_holistic is unchanged.
        // [ADDED 2026-12-15] Dates as DD-MMM-YYYY and one tooltip per chart - before the number check below.
        var html = Insights.Presentation.ReaderFormatFixer.Fix(result.Value);
        html = Insights.Presentation.PopupTextCssInjector.Inject(html);
        if (input.DimensionName is { } dimension
            && input.DimensionRowsJson is not null
            && input.DimensionRowsJson.TryGetValue(dimension, out var rowsJson))
        {
            string? totalsJson = null;
            input.DimensionControlTotalsJson?.TryGetValue(dimension, out totalsJson);
            html = Insights.Presentation.DimensionDataInjector.Inject(html, dimension, rowsJson, totalsJson);

            // The fabricated-number check - detection only; the orchestrator decides to re-render
            // or refuse. [FIX 2026-09-27] The narrative is deliberately NOT trusted as a source:
            // PublishGate only checks which assertion ids it cites, never the numbers in its prose,
            // so trusting it let a number the narrative model invented reach the page unchecked.
            // Every number traces to rows / totals / assertions only (calibrated that way: 0 false
            // alarms on 12 real renders).
            // [FIX 2026-09-28, found live] The data_quality notes ARE trusted: the SQL procedure
            // writes them (e.g. "99.8% populated"), no model does - flagging them re-rendered a
            // correct Departments page for nothing.
            var untraced = Insights.Presentation.ReportNumberTracer.FindUntraced(
                html, rowsJson, totalsJson, input.Assertions, trustedTexts: DataQualityDetails(input.DataQualityJson));
            // [ADDED 2026-12-17] After the number check: the script is fixed code, its numbers are not the report's.
            return new RenderHtmlOutput(Insights.Presentation.ScrolledTooltipInjector.Inject(html), result.TotalTokens, untraced);
        }

        return new RenderHtmlOutput(Insights.Presentation.ScrolledTooltipInjector.Inject(html), result.TotalTokens);
    }

    private static IReadOnlyList<string> DataQualityDetails(string? dataQualityJson)
    {
        if (string.IsNullOrWhiteSpace(dataQualityJson))
            return [];
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(dataQualityJson);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
                return [];
            return doc.RootElement.EnumerateArray()
                .Where(e => e.ValueKind == System.Text.Json.JsonValueKind.Object && e.TryGetProperty("Detail", out _))
                .Select(e => e.GetProperty("Detail").GetString() ?? "")
                .ToList();
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }
}
