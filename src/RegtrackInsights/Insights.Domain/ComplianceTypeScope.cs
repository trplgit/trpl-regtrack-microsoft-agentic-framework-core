namespace Insights.Domain;

/// <summary>
/// [ADDED 2026-12-16] Which Compliance Types a dimension's numbers hold: all four statutory types, like the RegTrack
/// dashboard (sql/v7-detailed-report-parity 05-13), or the two internal types (file 14). The two groups are never added
/// together. One list, so the report header and the analyst's lookup table cannot disagree. Add a dimension here only
/// together with its SQL.
/// </summary>
public static class ComplianceTypeScope
{
    public const string AllFourLabel = "Statutory, Statutory Checklist, Event Based and Event Based Checklist";

    public const string InternalLabel = "Internal and Internal Checklist";

    /// <summary>The types for the report header, or null for a dimension that does not name them.</summary>
    public static string? LabelFor(string? dimensionName) =>
        IsInternalOnly(dimensionName) ? InternalLabel : CountsAllFour(dimensionName) ? AllFourLabel : null;

    public static bool CountsAllFour(string? dimensionName) =>
        dimensionName is "Risk" or "Nature" or "TimelinessFY" or "ForwardPipeline"
            or "EvidenceIntegrity" or "ForwardRisk" or "CoverageGaps";

    /// <summary>
    /// [ADDED 2026-12-17, testers] The procedures' 'compliance_types' note repeats what the report header already says,
    /// and the writer was told to show every note, so pages gave it a section of its own. The header names the types
    /// once; the note stops here and reaches no writing step.
    /// </summary>
    public static List<DataQualityNote> WithoutTypesNote(IEnumerable<DataQualityNote> notes) =>
        notes.Where(n => !string.Equals(n.Issue, "compliance_types", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>The analyst's lookup table holds statutory compliances, so these dimensions must not be given it.</summary>
    public static bool IsInternalOnly(string? dimensionName) => dimensionName is "Internal";
}
