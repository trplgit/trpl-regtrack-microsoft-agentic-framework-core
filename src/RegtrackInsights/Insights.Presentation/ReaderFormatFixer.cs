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
/// Pure string transform, no I/O.
/// </summary>
public static partial class ReaderFormatFixer
{
    public static string Fix(string html) => MoveChartTitles(FixDates(html));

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

    private static string MoveInMarkup(string markup) =>
        ChartTitle().Replace(markup, m =>
        {
            var name = WebUtility.HtmlEncode(WebUtility.HtmlDecode(m.Groups["title"].Value).Trim());
            var open = NameAttribute().Replace(m.Groups["open"].Value, "");
            return name.Length == 0 ? $"{open}>" : $"{open} aria-label=\"{name}\">";
        });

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
