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
}
