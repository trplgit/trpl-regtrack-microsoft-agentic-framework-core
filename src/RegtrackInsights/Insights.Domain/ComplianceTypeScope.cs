namespace Insights.Domain;

/// <summary>
/// [ADDED 2026-12-16] Which Compliance Types a dimension's numbers hold: all four statutory types, like the RegTrack
/// dashboard (sql/v7-detailed-report-parity 05-13), or the two internal types (file 14). The two groups are never added
/// together. The report does not name them (testers, 2026-12-17); the analyst's lookup table must hold the same ones.
/// Add a dimension here only together with its SQL.
/// </summary>
public static class ComplianceTypeScope
{
    public static bool CountsAllFour(string? dimensionName) =>
        dimensionName is "Risk" or "Nature" or "TimelinessFY" or "ForwardPipeline"
            or "EvidenceIntegrity" or "ForwardRisk" or "CoverageGaps";

    /// <summary>
    /// [2026-12-17, testers] Notes of the procedures that the reader does not want on the page. The writers are told to
    /// show every note, so these stop here and reach no writing step: which types are counted, "Overdue changes between
    /// runs", and pending or rejected penalties, which the RegTrack dashboard does not show either.
    /// </summary>
    private static readonly HashSet<string> NotForTheReader = new(StringComparer.OrdinalIgnoreCase)
        { "compliance_types", "flow_metric_drift", "penalty_pending", "penalty_other" };

    public static List<DataQualityNote> ForTheReader(IEnumerable<DataQualityNote> notes) =>
        notes.Where(n => !NotForTheReader.Contains(n.Issue ?? "")).ToList();

    /// <summary>The analyst's lookup table holds statutory compliances, so these dimensions must not be given it.</summary>
    public static bool IsInternalOnly(string? dimensionName) => dimensionName is "Internal";
}
