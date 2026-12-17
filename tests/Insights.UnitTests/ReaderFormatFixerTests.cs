using Insights.Domain;
using Insights.Presentation;

namespace Insights.UnitTests;

public sealed class ReaderFormatFixerTests
{
    [Fact]
    public void IsoDates_InVisibleText_BecomeDayMonthYear() =>
        Assert.Equal("<p>01-APR-2026 to 30-JUN-2026</p>", ReaderFormatFixer.Fix("<p>2026-04-01 to 2026-06-30</p>"));

    [Fact]
    public void DayFirstNumericDates_BecomeTheReaderFormat() =>
        Assert.Equal("<p>01-APR-2026 to 30-JUN-2026</p>", ReaderFormatFixer.Fix("<p>01-04-2026 to 30-06-2026</p>"));

    [Theory]
    [InlineData("<script>const d = '2026-04-01';</script>")]
    [InlineData("<i data-day=\"2026-04-01\"></i>")]
    [InlineData("<p>ID 12026-04-011</p>")]
    [InlineData("<p>2026-13-45</p>")]
    [InlineData("<p>The Rules, 12 March 1990</p>")]
    public void EverythingElse_IsLeftAlone(string html) => Assert.Equal(html, ReaderFormatFixer.Fix(html));

    [Fact]
    public void ChartTitle_MovesToAriaLabel_SoTheBrowserShowsNoSecondTooltip() =>
        Assert.Equal(
            "<svg id=\"a\" role=\"img\" aria-label=\"Due &amp; overdue\"><desc id=\"d\">x</desc></svg>",
            ReaderFormatFixer.Fix("<svg id=\"a\" role=\"img\" aria-labelledby=\"t d\">\n <title id=\"t\">Due &amp; overdue</title><desc id=\"d\">x</desc></svg>"));

    [Theory]
    [InlineData("<head><title>Adi Demo Customer</title></head>")]
    [InlineData("<svg><rect><title>High: 15</title></rect></svg>")]
    [InlineData("<script>s = '<svg><title>x</title></svg>';</script>")]
    public void PageTitle_MarkTitles_AndScripts_AreLeftAlone(string html) => Assert.Equal(html, ReaderFormatFixer.Fix(html));

    [Fact]
    public void ReaderDates_AreNotReportedAsInventedNumbers() =>
        Assert.Equal("421", Assert.Single(ReportClaimExtractor.ExtractNumbers("421 overdue, 15-DEC-2026 to 31-MAR-2027")));

    [Fact]
    public void ForwardPipelineRows_CarryTheirRealDates_AndDoNotHideInventedNumbers()
    {
        var row = Assert.Single(ForwardPipelineRow.WithDates(
            [new ForwardPipelineRow { WindowLabel = "15-30d", MinDaysOut = 15, MaxDaysOut = 30, DueCount = 21 }], new DateTime(2026, 12, 15, 18, 0, 0)));

        Assert.Equal("30-DEC-2026", row.DueFrom);
        Assert.Equal("14-JAN-2027", row.DueTo);
        Assert.Empty(ReportClaimExtractor.NumbersToIgnore("""[{"DueFrom":"30-DEC-2026"}]"""));
    }

    [Fact]
    public void TimelinessPeriods_ShowTheRealLastDay_EverywhereTheLabelAppears()
    {
        var r = ReaderDateLabels.WithReaderPeriods(
            new DimensionResult<TimelinessFYControlTotals, TimelinessFYRow>("TimelinessFY",
                new TimelinessFYControlTotals { CurrentFyLabel = "2026-04-01 to 2026-07-01", PreviousFyLabel = "2025-04-01 to 2025-07-01" },
                [new TimelinessFYRow { FYLabel = "2025-04-01 to 2025-07-01", CompletedEvents = 99 }], [],
                [new Assertion("A-CURRENT", "ontime_pct", "2026-04-01 to 2026-07-01", 46m, null, null, null, null, null, null)], [],
                [new DataQualityNote { Issue = "window", Detail = "one year earlier (2025-04-01 to 2025-07-01)." }]),
            new DateTime(2026, 4, 1), new DateTime(2026, 7, 1));

        Assert.Equal("01-APR-2026 to 30-JUN-2026", r.ControlTotals.CurrentFyLabel);
        Assert.Equal("01-APR-2025 to 30-JUN-2025", Assert.Single(r.Rows).FYLabel);
        Assert.Equal(99, r.Rows[0].CompletedEvents);
        Assert.Equal("01-APR-2026 to 30-JUN-2026", Assert.Single(r.Assertions).ScopeLabel);
        Assert.Equal("one year earlier (01-APR-2025 to 30-JUN-2025).", Assert.Single(r.DataQuality).Detail);
    }

    [Theory]
    [InlineData("<p>Due in this period only. Each Due Date counts once, so one compliance may be counted more than once. Overdue can change between runs.</p>", "<p>Due in this period only. </p>")]
    [InlineData("<ul><li>A compliance due 3 times counts 3 times.</li><li>Kept 71.1% here.</li></ul>", "<ul><li>Kept 71.1% here.</li></ul>")]
    [InlineData("<p>Overall is 71.1%. Counts Statutory, Statutory Checklist, Event Based and Event Based Checklist.</p>", "<p>Overall is 71.1%. </p>")]
    [InlineData("<p>Statutory Checklist: 20 Overdue.</p>", "<p>Statutory Checklist: 20 Overdue.</p>")]
    [InlineData("<script>var a='changes between runs.';</script>", "<script>var a='changes between runs.';</script>")]
    [InlineData("<div class=\"note\">Kept. The next-<span>90</span>-days count uses live data and can change between runs.</div>", "<div class=\"note\">Kept. </div>")]
    [InlineData("<div class=\"note\">The next-<span>90</span>-days count can change between runs.</div><p>x</p>", "<p>x</p>")]
    public void SentencesTheTestersDoNotWant_GoAsAWhole(string html, string expected) =>
        Assert.Equal(expected, ReaderFormatFixer.Fix(html));

    [Theory]
    [InlineData("<strong>Reporting window: <span class=\"tnum\">17-DEC-2026</span> to <span>17-MAR-2027</span></strong>", "<strong>Reporting window: 17-DEC-2026 to 17-MAR-2027</strong>")]
    [InlineData("<div><span>Reporting window: <b>01-APR-2026</b> to 30-JUN-2026</span><span>x</span></div>", "<div><span>Reporting window: 01-APR-2026 to 30-JUN-2026</span><span>x</span></div>")]
    [InlineData("<div><strong>Reporting window: 01-APR-2026 to 30-JUN-2026 \u00b7 Statutory, Statutory Checklist, Event Based and Event Based Checklist</strong><span>Second line.</span></div>", "<div><strong>Reporting window: 01-APR-2026 to 30-JUN-2026</strong><span>Second line.</span></div>")]
    public void DateLine_StaysInOnePiece(string html, string expected) =>
        Assert.Equal(expected, ReaderFormatFixer.Fix(html));
}
