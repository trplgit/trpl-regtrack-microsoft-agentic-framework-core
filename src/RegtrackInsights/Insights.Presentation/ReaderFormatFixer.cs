using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Insights.Domain;

namespace Insights.Presentation;

/// <summary>
/// [ADDED 2026-12-15] Two things testers reported that a prompt rule alone cannot guarantee:
///  - dates printed as 2026-04-01 (copied from SQL labels). Every ISO date in the page's visible text
///    becomes DD-MMM-YYYY (01-APR-2026), and so does a day-first 01-04-2026, the format used before 2026-12-16. Scripts, styles and tag attributes are never touched - page scripts may
///    parse ISO dates. Written-out dates ("12 March 1990") are left alone: they can be part of an Act's name.
///  - two tooltips at once. A chart's own SVG title is shown by the browser as a native tooltip on
///    top of the page's tooltip. The title's text moves to aria-label, which screen readers use and
///    browsers never show. Titles on single marks are left alone: they can be a mark's only tooltip.
///  - [ADDED 2026-12-17] sentences the testers do not want on any report: "each Due Date counts once", "can change between
///    runs" and the list of compliance types. A whole sentence goes, never a part of one.
///  - [ADDED 2026-12-17] the date line at the top broken over several lines, because the page put its dates in
///    their own elements.
/// Pure string transform, no I/O.
/// </summary>
public static partial class ReaderFormatFixer
{
    public static string Fix(string html) => RemoveUnwantedSentences(KeepDateLineTogether(MoveChartTitles(FixDates(html))));

    private static readonly string[] IsoOrDayFirst = ["yyyy-MM-dd", "dd-MM-yyyy"];

    internal static string FixDates(string html) =>
        NotTextOrIsoDate().Replace(html, m =>
            m.Groups["date"].Success
            && DateTime.TryParseExact(m.Value, IsoOrDayFirst, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? ReaderDate.Text(d)
                : m.Value);

    internal static string MoveChartTitles(string html) =>
        // Split keeps the captured scripts as their own parts; those go back unchanged.
        string.Concat(Script().Split(html)
            .Select(p => p.StartsWith("<script", StringComparison.OrdinalIgnoreCase) ? p : MoveInMarkup(p)));

    // Only complete elements that hold a number or a date are unwrapped; the line ends at its own closing tag.
    internal static string KeepDateLineTogether(string html) =>
        DateLine().Replace(html, m => TypesAtTheEnd().Replace(DateElement().Replace(m.Value, "${text}"), ""));

    internal static string RemoveUnwantedSentences(string html)
    {
        // First whole paragraphs, where a number or word of the sentence can sit in its own element.
        var paragraphs = Paragraph().Replace(html, m =>
        {
            if (!m.Groups["inner"].Success)
                return m.Value;
            var inner = m.Groups["inner"].Value;
            var kept = UnwantedSentence().Replace(inner, x => InlineOpen().Count(x.Value) == InlineClose().Count(x.Value) ? "" : x.Value);
            if (kept.Length == inner.Length)
                return m.Value;
            var body = string.IsNullOrWhiteSpace(kept) ? Removed : kept;
            return $"{m.Groups["open"].Value}{body}{m.Groups["close"].Value}";
        });
        var marked = TextOnly().Replace(paragraphs, m =>
        {
            if (!m.Groups["text"].Success)
                return m.Value;
            var kept = UnwantedSentence().Replace(m.Value, "");
            if (kept.Length == m.Value.Length)
                return m.Value;
            return string.IsNullOrWhiteSpace(kept) ? Removed : kept;
        });
        // A paragraph, list line or note that held nothing else goes with its sentence.
        return EmptiedElement().Replace(marked, "").Replace(Removed, "");
    }

    private const string Removed = "\uE000";

    private static string MoveInMarkup(string markup) =>
        ChartTitle().Replace(markup, m =>
        {
            var name = WebUtility.HtmlEncode(WebUtility.HtmlDecode(m.Groups["title"].Value).Trim());
            var open = NameAttribute().Replace(m.Groups["open"].Value, "");
            return name.Length == 0 ? $"{open}>" : $"{open} aria-label=\"{name}\">";
        });

    [GeneratedRegex(@"Reporting window:(?:[^<]|<(?<tag>span|time|b|em|strong)\b[^>]*>(?:[^<]{0,40}\d[^<]{0,40})</\k<tag>\s*>)*", RegexOptions.IgnoreCase)]
    private static partial Regex DateLine();

    [GeneratedRegex(@"<(?<tag>span|time|b|em|strong)\b[^>]*>(?<text>[^<]{0,40}\d[^<]{0,40})</\k<tag>\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex DateElement();

    [GeneratedRegex(@"\s*·\s*(?:Statutory, Statutory Checklist|Internal and Internal Checklist)[^<]*", RegexOptions.IgnoreCase)]
    private static partial Regex TypesAtTheEnd();

    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1\s*>|<[^>]*>|(?<text>[^<]+)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex TextOnly();

    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1\s*>|(?<open><(?<tag>p|li|div|small)\b[^>]*>)(?<inner>(?:[^<]|</?(?:span|b|strong|em|i|time)\b[^>]*>)*)(?<close></\k<tag>\s*>)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Paragraph();

    [GeneratedRegex(@"<[a-z]", RegexOptions.IgnoreCase)]
    private static partial Regex InlineOpen();

    [GeneratedRegex(@"</[a-z]", RegexOptions.IgnoreCase)]
    private static partial Regex InlineClose();

    // One whole sentence: from the start of the text (or after a full stop) to its own full stop. A point inside a number does not end it.
    [GeneratedRegex(@"(?:(?<=^\s*)|(?<=[.!?]\s+))(?=(?-i:[A-Z0-9]))(?!Reporting window:)(?:(?![.!?](?:\s|$)).)*?(?:\bbetween runs\b|\bfrom run to run\b|\beach due date (?:counts|is counted) once\b|\bcompliance (?:may|can) be counted more than once\b|\bcompliance is counted once when\b|\bcompliance due \d+ times counts\b|\bStatutory Checklist\b(?:(?![.!?](?:\s|$)).)*\bEvent Based Checklist\b)(?:(?![.!?](?:\s|$)).)*(?:[.!?](?=\s|$)\s*|$)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex UnwantedSentence();

    [GeneratedRegex(@"<(?<tag>p|li|div|small|span)\b[^>]*>\s*\uE000\s*</\k<tag>\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex EmptiedElement();

    // Scripts, styles and whole tags are matched first (and returned as they are), so only text is left for the date.
    [GeneratedRegex(@"<(script|style)\b[^>]*>.*?</\1\s*>|<[^>]*>|(?<date>(?<![\w-])(?:\d{4}-\d{2}-\d{2}|\d{2}-\d{2}-\d{4})(?![\w-]))", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex NotTextOrIsoDate();

    [GeneratedRegex(@"(<script\b[^>]*>.*?</script\s*>)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Script();

    // The title that names the whole chart: the first thing inside <svg>.
    [GeneratedRegex(@"(?<open><svg\b[^>]*)>\s*<title\b[^>]*>(?<title>[^<]*)</title\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex ChartTitle();

    [GeneratedRegex(@"\s+aria-label(?:ledby)?\s*=\s*(?:""[^""]*""|'[^']*')", RegexOptions.IgnoreCase)]
    private static partial Regex NameAttribute();
}
