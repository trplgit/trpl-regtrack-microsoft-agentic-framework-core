namespace Insights.Presentation;

/// <summary>
/// [ADDED 2026-12-16, found live] Pop-ups ("How it is calculated", "How to read this chart") sit
/// inside the text they explain. Inside the page headline they inherited its letter-spacing
/// (-.035em of a 50px font, about -1.75px), bold and tight line height, so their 11-14px words ran
/// together. This resets the text style at the pop-up's own edge, whatever it sits in. Elements
/// inside that set their own style (title, formula label) keep it. Pure string transform.
/// </summary>
public static class PopupTextCssInjector
{
    internal const string Style =
        "<style>.hr-panel{letter-spacing:normal;word-spacing:normal;line-height:1.5;font-weight:400;"
        + "text-transform:none;text-align:left;white-space:normal}</style>";

    /// <summary>Added last in the head, so it wins over the page's own .hr-panel rule. No pop-up or no head: unchanged.</summary>
    public static string Inject(string html)
    {
        if (!html.Contains("hr-panel", StringComparison.Ordinal) || html.Contains(Style, StringComparison.Ordinal))
            return html;

        var headClose = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return headClose < 0 ? html : html.Insert(headClose, Style);
    }
}
