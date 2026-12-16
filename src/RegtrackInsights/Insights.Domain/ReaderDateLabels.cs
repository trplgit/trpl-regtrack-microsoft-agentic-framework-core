namespace Insights.Domain;

/// <summary>
/// [ADDED 2026-12-15] Puts reader dates (DD-MMM-YYYY, last day INCLUDED) on the two dimensions whose
/// dates come out of the data itself. Words only - no count or percentage is touched.
/// </summary>
public static class ReaderDateLabels
{
    /// <summary>ForwardPipeline: the five day groups get their real first and last due date, from the
    /// procedure's own as-of date, so the page can draw a timeline.</summary>
    public static DimensionResult<ForwardPipelineControlTotals, ForwardPipelineRow> WithDueDates(
        DimensionResult<ForwardPipelineControlTotals, ForwardPipelineRow> r) =>
        new(r.Dimension, r.ControlTotals,
            ForwardPipelineRow.WithDates(r.Rows, r.ControlTotals.AsOfUtc),
            r.Detectors, r.Assertions, r.Findings, r.DataQuality);

    /// <summary>
    /// TimelinessFY: the procedure labels its two periods "2026-04-01 to 2026-07-01" - ISO, and ending on the
    /// day AFTER the last day counted. Page scripts print that label, so it is corrected here, everywhere it appears.
    /// </summary>
    public static DimensionResult<TimelinessFYControlTotals, TimelinessFYRow> WithReaderPeriods(
        DimensionResult<TimelinessFYControlTotals, TimelinessFYRow> r, DateTime windowStart, DateTime windowEndExclusive)
    {
        var totals = r.ControlTotals;
        var current = ReaderDate.Range(windowStart, windowEndExclusive.AddDays(-1));
        // The procedure's previous period is DATEADD(YEAR, -1) on both ends.
        var previous = ReaderDate.Range(windowStart.AddYears(-1), windowEndExclusive.AddYears(-1).AddDays(-1));

        string Text(string text)
        {
            if (totals.CurrentFyLabel.Length > 0) text = text.Replace(totals.CurrentFyLabel, current, StringComparison.Ordinal);
            if (totals.PreviousFyLabel.Length > 0) text = text.Replace(totals.PreviousFyLabel, previous, StringComparison.Ordinal);
            return text;
        }

        return new(r.Dimension,
            totals with { CurrentFyLabel = Text(totals.CurrentFyLabel), PreviousFyLabel = Text(totals.PreviousFyLabel) },
            r.Rows.Select(x => x with { FYLabel = Text(x.FYLabel) }).ToList(),
            r.Detectors,
            r.Assertions.Select(a => a with { ScopeLabel = Text(a.ScopeLabel) }).ToList(),
            r.Findings.Select(f => f with { Headline = Text(f.Headline) }).ToList(),
            r.DataQuality.Select(n => n with { Detail = Text(n.Detail) }).ToList());
    }
}
