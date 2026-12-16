using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Insights.Presentation;

/// <summary>
/// [ADDED 2026-09-27] Deterministic helpers for the testers' reasoning file: what a reader actually
/// sees on the finished report, which numbers it shows, and which of those numbers the reasoning
/// file failed to explain. The explainer model is asked to cover every number; this is the check
/// that it did - any number it skipped is listed for manual checking instead of silently missed.
/// </summary>
public static partial class ReportClaimExtractor
{
    /// <summary>Visible text: scripts (including the injected data block), styles and tags removed, entities decoded.</summary>
    public static string VisibleText(string html)
    {
        var text = ScriptOrStyle().Replace(html, " ");
        text = BlockBreak().Replace(text, "\n");
        text = Tag().Replace(text, " ");
        text = WebUtility.HtmlDecode(text);
        text = SpacesAndTabs().Replace(text, " ");
        text = BlankLines().Replace(text, "\n");
        return text.Trim();
    }

    /// <summary>
    /// Distinct numbers shown in the text, in order of first appearance. Dates, bare years
    /// (1900-2099) and anything in <paramref name="ignore"/> (digits inside names, id values) are
    /// skipped - they are labels, not claims.
    /// </summary>
    public static IReadOnlyList<string> ExtractNumbers(string text, IReadOnlySet<string>? ignore = null)
    {
        var withoutDates = ClockTime().Replace(DateLike().Replace(text, " "), " ");
        var seen = new HashSet<string>();
        var result = new List<string>();
        foreach (Match m in NumberToken().Matches(withoutDates))
        {
            var token = m.Value;
            var bare = token.TrimEnd('%').Replace(",", "");
            if (!token.EndsWith('%') && !bare.Contains('.') && bare.Length == 4 && (bare.StartsWith("19") || bare.StartsWith("20")))
                continue; // a year
            if (!token.EndsWith('%') && ignore is not null && ignore.Contains(bare))
                continue;
            if (seen.Add(token))
                result.Add(token);
        }
        return result;
    }

    /// <summary>
    /// Numbers that label things rather than claim anything: every digit run inside a text field of
    /// the rows (a law named "... Act, 1955") and every value of an id field (ActID, UserID ...).
    /// </summary>
    public static IReadOnlySet<string> NumbersToIgnore(string? rowsJson)
    {
        var ignore = new HashSet<string>();
        AddIgnoredFromRowsArray(ignore, rowsJson);
        return ignore;
    }

    /// <summary>
    /// [ADDED 2026-10-01] fixed_holistic (Entity) shape - up to 15 dimensions' worth of rows, each
    /// already a {Rows, ControlTotals, DataQuality} JSON object (FetchDimensionsOutput.DimensionResults'
    /// own real per-dimension serialization, unchanged) instead of one dimension's bare rows array.
    /// Same ignore rule as <see cref="NumbersToIgnore(string?)"/>, just applied across every
    /// dimension's own "Rows" property instead of one - without this, every real ActID/BranchID/
    /// UserID on a fixed_holistic report would misreport as an "unexplained number" in the
    /// completeness check, since none of them would ever be in the ignore set.
    /// </summary>
    public static IReadOnlySet<string> NumbersToIgnore(IReadOnlyDictionary<string, string>? allDimensionDataJson)
    {
        var ignore = new HashSet<string>();
        if (allDimensionDataJson is null)
            return ignore;

        foreach (var dimensionJson in allDimensionDataJson.Values)
        {
            using var doc = System.Text.Json.JsonDocument.Parse(dimensionJson);
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && doc.RootElement.TryGetProperty("Rows", out var rows))
            {
                AddIgnoredFromRowsElement(ignore, rows);
            }
        }
        return ignore;
    }

    private static void AddIgnoredFromRowsArray(HashSet<string> ignore, string? rowsJson)
    {
        if (string.IsNullOrWhiteSpace(rowsJson))
            return;

        using var doc = System.Text.Json.JsonDocument.Parse(rowsJson);
        AddIgnoredFromRowsElement(ignore, doc.RootElement);
    }

    private static void AddIgnoredFromRowsElement(HashSet<string> ignore, System.Text.Json.JsonElement rows)
    {
        if (rows.ValueKind != System.Text.Json.JsonValueKind.Array)
            return;

        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != System.Text.Json.JsonValueKind.Object)
                continue;
            foreach (var field in row.EnumerateObject())
            {
                if (field.Value.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    // A DD-MMM-YYYY value or range (ForwardPipeline's DueFrom, TimelinessFY's FYLabel) is already skipped as a date;
                    // adding its "15" and "12" here would let an invented 15 through unchecked.
                    if (ReaderDateOnly().IsMatch(field.Value.GetString() ?? ""))
                        continue;
                    foreach (Match d in DigitRun().Matches(field.Value.GetString() ?? ""))
                        ignore.Add(d.Value);
                }
                else if (field.Value.ValueKind == System.Text.Json.JsonValueKind.Number
                         && (field.Name.EndsWith("ID", StringComparison.Ordinal) || field.Name.EndsWith("Id", StringComparison.Ordinal)))
                {
                    ignore.Add(field.Value.GetRawText());
                }
            }
        }
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitRun();

    /// <summary>Numbers whose VALUE never appears in the markdown (84.8% matches 84.80, 21,751 matches 21751).</summary>
    public static IReadOnlyList<string> FindUnexplained(IReadOnlyList<string> numbers, string markdown)
    {
        var present = new List<decimal>();
        foreach (Match m in NumberToken().Matches(markdown))
            if (TryValue(m.Value, out var v))
                present.Add(v);

        return numbers
            .Where(n => !TryValue(n, out var v) || !present.Any(p => Math.Abs(p - v) < 0.005m))
            .ToList();
    }

    private static bool TryValue(string token, out decimal value) =>
        decimal.TryParse(token.TrimEnd('%').Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out value);

    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptOrStyle();

    [GeneratedRegex(@"<\s*(br\s*/?|/p|/li|/h[1-6]|/div|/tr|/section|/article|/header|/aside)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockBreak();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"[ \t\r\f\v]+")]
    private static partial Regex SpacesAndTabs();

    [GeneratedRegex(@"\n\s*\n+")]
    private static partial Regex BlankLines();

    // "27 Sep 2026", "Sep 27, 2026", "2026-09-28", "28-SEP-2026" (ReaderDate), "28-09-2026" (before 2026-12-16), and a fiscal-year label "FY26-27" / "FY2026-27"
    // [FIX 2026-10-27, found in a real Risk lab render] The quarter label ReportPeriod builds
    // ("Q2 FY26-27") leaked "27" - "FY26" is glued to letters, but the hyphen leaves the end year
    // free - so every FY2026-27 report was flagged unless its own data happened to hold a 27.
    [GeneratedRegex(@"\bFY\s?\d{2,4}\s?[-/]\s?\d{2,4}\b|\b\d{1,2}\s+(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\.?\s+\d{4}\b|\b(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)[a-z]*\.?\s+\d{1,2},?\s+\d{4}\b|\b\d{4}-\d{2}-\d{2}\b|\b\d{2}-\d{2}-\d{4}\b|\b\d{2}-(?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)-\d{4}\b", RegexOptions.IgnoreCase)]
    private static partial Regex DateLike();

    [GeneratedRegex(@"^\d{2}-(?:\d{2}|[A-Z]{3})-\d{4}(?: to \d{2}-(?:\d{2}|[A-Z]{3})-\d{4})?$")]
    private static partial Regex ReaderDateOnly();

    // "09:34", "09:34:12 UTC" - a time of day, not a claim.
    [GeneratedRegex(@"\b\d{1,2}:\d{2}(?::\d{2})?\b")]
    private static partial Regex ClockTime();

    // A number not glued to letters on either side ("12m" and "FY2026" are labels, not claims).
    [GeneratedRegex(@"(?<![\w.,])\d{1,3}(?:,\d{3})+(?:\.\d+)?%?(?![\w])|(?<![\w.,])\d+(?:\.\d+)?%?(?![\w])")]
    private static partial Regex NumberToken();
}
