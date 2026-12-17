using System.Text.Json;
using Insights.Domain;

namespace Insights.Agents;

/// <summary>
/// [ADDED 2026-09-27] The report's period, ready to print in the report header ("Last 30 days ·
/// 29-AUG-2026 to 27-SEP-2026"), carried from RenderHtmlActivity down to the render agent's payload
/// (<c>report_period</c>) without changing <c>IReportHtmlAgent.RenderAsync</c>'s shape - same
/// AsyncLocal-per-activity-call pattern as <see cref="LangfuseSessionContext"/>. Built in code
/// from the real window so the model never has to work out (or invent) a date range. Null when
/// the report has no window (BacklogAging - counted as of today).
/// </summary>
public static class ReportPeriodContext
{
    private static readonly AsyncLocal<string?> Current = new();

    public static string? CurrentLabel => Current.Value;

    /// <code>using var _ = ReportPeriodContext.Push(ReportPeriodContext.Describe(period, ws, we));</code>
    public static IDisposable Push(string? label)
    {
        var previous = Current.Value;
        Current.Value = label;
        return new Popper(previous);
    }

    /// <summary>
    /// "Last 30 days · 29-AUG-2026 to 27-SEP-2026", "Q1 FY2026-27 · 01-APR-2026 to 30-JUN-2026".
    /// <paramref name="windowEnd"/> is exclusive (the day after the last day), as the procedures use it.
    /// </summary>
    public static string? Describe(string? period, DateTime? windowStart, DateTime? windowEnd)
    {
        if (windowStart is not { } ws || windowEnd is not { } we || we <= ws)
            return null;

        var lastDay = we.Date.AddDays(-1);
        var range = ReaderDate.Range(ws, lastDay);

        var p = period?.Trim().ToLowerInvariant();
        string? name = p switch
        {
            "last_30_days" => "Last 30 days",
            "last_60_days" => "Last 60 days",
            "last_90_days" => "Last 90 days",
            "q1" or "q2" or "q3" or "q4" => $"{p.ToUpperInvariant()} FY{FyStartYear(ws)}-{(FyStartYear(ws) + 1) % 100:00}",
            _ => null,
        };
        return name is null ? range : $"{name} · {range}";
    }

    /// <summary>
    /// [ADDED 2026-09-28] Same as <see cref="Describe"/>, but null for a dimension that ignores the
    /// window (BacklogAging - counted as of the run date; Licence follows the period since 2026-09-29): a Q2 request still carries a Q2
    /// window, and printing it over as-of-today data would state a period the numbers do not cover.
    /// A null dimension (fixed_holistic, several dimensions) keeps the window.
    /// </summary>
    public static string? DescribeFor(string? dimensionName, string? period, DateTime? windowStart, DateTime? windowEnd) =>
        // TimelinessFY and EvidenceIntegrity are not REQUIRED to have a window, but they count inside it when
        // the request carries one (FetchDimensionsActivity) - so it is true, and it is printed (2026-12-15).
        dimensionName is not null && dimensionName is not ("TimelinessFY" or "EvidenceIntegrity") && !Insights.Domain.ReportPeriodRequestParser.WindowRequiredDimensions.Contains(dimensionName)
            ? null
            : Describe(period, windowStart, windowEnd);

    /// <summary>
    /// [ADDED 2026-12-15] ForwardPipeline and ForwardRisk look 90 days ahead from the run date, whatever
    /// period was requested. Their pages had no dates at all ("there is no timeline"). Built from the
    /// procedure's own as-of date (control totals), so the header covers exactly the days counted.
    /// Null for every other dimension, or when the as-of date is missing - never guessed.
    /// </summary>
    public static string? DescribeNext90Days(string? dimensionName, string? controlTotalsJson) =>
        dimensionName is "ForwardPipeline" or "ForwardRisk" && AsOf(controlTotalsJson) is { } asOf
            ? $"Next 90 days \u00b7 {ReaderDate.Range(asOf.Date, asOf.Date.AddDays(90))}"
            : null;

    /// <summary>
    /// [ADDED 2026-12-17, testers] TimelinessFY and EvidenceIntegrity asked for without a period count the current
    /// financial year up to today (FetchDimensionsActivity), but their pages showed no dates. Same dates, from the
    /// procedure's own as-of date. Null when a window was given, for every other dimension, or without that date.
    /// </summary>
    public static string? DescribeFyToDate(string? dimensionName, DateTime? windowStart, DateTime? windowEnd, string? controlTotalsJson) =>
        dimensionName is "TimelinessFY" or "EvidenceIntegrity"
            && (windowStart is null || windowEnd is null)
            && AsOf(controlTotalsJson) is { } asOf
            ? $"Financial year to date \u00b7 {ReaderDate.Range(new DateTime(ReportPeriodResolver.CurrentFyStartYear(asOf), 4, 1), asOf.Date)}"
            : null;

    private static DateTime? AsOf(string? controlTotalsJson)
    {
        if (string.IsNullOrWhiteSpace(controlTotalsJson))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(controlTotalsJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("AsOfUtc", out var value)
                && value.ValueKind == JsonValueKind.String
                && value.TryGetDateTime(out var asOf)
                && asOf.Year >= 2000
                ? asOf
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// [ADDED 2026-12-16] Names the Compliance Types the numbers hold, after the period, so a reader can
    /// pick the same ones in RegTrack. Only for the dimensions in <see cref="ComplianceTypeScope"/>.
    /// </summary>
    public static string? WithComplianceTypes(string? dimensionName, string? label) =>
        label is not null && ComplianceTypeScope.LabelFor(dimensionName) is { } types
            ? $"{label} · {types}"
            : label;

    /// <summary>Indian financial year: 1 April - 31 March.</summary>
    private static int FyStartYear(DateTime d) => d.Month >= 4 ? d.Year : d.Year - 1;

    private sealed class Popper(string? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}
