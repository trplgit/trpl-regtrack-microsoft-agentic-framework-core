using Insights.Agents;

namespace Insights.UnitTests;

public sealed class ReportPeriodContextTests
{
    [Fact]
    public void LastNDays_ShowsTheNameAndTheRealRange_EndDateInclusive()
    {
        // The procedures' window end is exclusive (the day after the last day).
        var label = ReportPeriodContext.Describe("last_30_days", new DateTime(2026, 8, 29), new DateTime(2026, 9, 28));

        Assert.Equal("Last 30 days · 29-AUG-2026 to 27-SEP-2026", label);
    }

    [Fact]
    public void Quarter_ShowsTheIndianFinancialYear()
    {
        var label = ReportPeriodContext.Describe("q4", new DateTime(2027, 1, 1), new DateTime(2027, 4, 1));

        Assert.Equal("Q4 FY2026-27 · 01-JAN-2027 to 31-MAR-2027", label);
    }

    [Fact]
    public void NoWindow_IsNull_SoTheReportSaysAsOfToday()
    {
        Assert.Null(ReportPeriodContext.Describe(null, null, null));
        Assert.Null(ReportPeriodContext.Describe("last_30_days", null, null));
    }

    [Theory]
    [InlineData("BacklogAging")]
    public void AsOfTodayDimension_GetsNoPeriod_EvenWhenTheRequestCarriedAWindow(string dimension)
    {
        Assert.Null(ReportPeriodContext.DescribeFor(dimension, "q2", new DateTime(2026, 7, 1), new DateTime(2026, 10, 1)));
    }

    [Theory]
    [InlineData("Act")]
    [InlineData("TimelinessFY")]
    [InlineData("EvidenceIntegrity")]
    [InlineData("Users")]
    [InlineData("Licence")] // [2026-09-29] follows the period now (sql/v2/24)
    [InlineData(null)]
    public void WindowedDimensionOrWholeReport_KeepsThePeriod(string? dimension)
    {
        Assert.Equal("Q2 FY2026-27 · 01-JUL-2026 to 30-SEP-2026",
            ReportPeriodContext.DescribeFor(dimension, "q2", new DateTime(2026, 7, 1), new DateTime(2026, 10, 1)));
    }

    [Fact]
    public void NarrativeRunContext_CarriesTodayAndTheRealRange()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(
            AnalystNarrativeAgentRunContext("Act", new DateTime(2026, 8, 29), new DateTime(2026, 9, 28)));

        Assert.Contains($"\"run_date\":\"{DateTime.UtcNow:yyyy-MM-dd}\"", json);
        Assert.Contains("29-AUG-2026", json);
        Assert.Contains("27-SEP-2026", json);
    }

    private static object AnalystNarrativeAgentRunContext(string dim, DateTime ws, DateTime we) =>
        Insights.Agents.MafAnalystNarrativeAgent.RunContext(dim, ws, we);

    [Fact]
    public void UnknownPeriodName_StillShowsTheRealRange()
    {
        Assert.Equal("01-SEP-2026 to 30-SEP-2026", ReportPeriodContext.Describe("custom", new DateTime(2026, 9, 1), new DateTime(2026, 10, 1)));
    }

    [Theory]
    [InlineData("ForwardPipeline")]
    [InlineData("ForwardRisk")]
    public void Next90Days_ShowsRealDates_FromTheProceduresOwnAsOfDate(string dimension)
    {
        Assert.Equal("Next 90 days · 15-DEC-2026 to 15-MAR-2027",
            ReportPeriodContext.DescribeNext90Days(dimension, """{"CustomerID":1,"AsOfUtc":"2026-12-15T18:00:00"}"""));
    }

    [Fact]
    public void Next90Days_IsNull_ForOtherDimensionsOrAMissingDate()
    {
        Assert.Null(ReportPeriodContext.DescribeNext90Days("Risk", """{"AsOfUtc":"2026-12-15T18:00:00"}"""));
        Assert.Null(ReportPeriodContext.DescribeNext90Days("ForwardRisk", """{"CustomerID":1}"""));
        Assert.Null(ReportPeriodContext.DescribeNext90Days("ForwardRisk", """{"AsOfUtc":"0001-01-01T00:00:00"}"""));
        Assert.Null(ReportPeriodContext.DescribeNext90Days("ForwardRisk", null));
    }

    [Theory]
    [InlineData("EvidenceIntegrity", "2026-12-17T13:00:00", "Financial year to date \u00b7 01-APR-2026 to 17-DEC-2026")]
    [InlineData("TimelinessFY", "2027-02-03T09:00:00", "Financial year to date \u00b7 01-APR-2026 to 03-FEB-2027")]
    [InlineData("Risk", "2026-12-17T13:00:00", null)]
    public void NoPeriodGiven_ShowsTheFinancialYearToDate(string dimension, string asOf, string? expected) =>
        Assert.Equal(expected, ReportPeriodContext.DescribeFyToDate(dimension, null, null, $$"""{"AsOfUtc":"{{asOf}}"}"""));

    [Fact]
    public void FinancialYearToDate_IsNull_WhenAPeriodWasGivenOrTheDateIsMissing()
    {
        const string totals = """{"AsOfUtc":"2026-12-17T13:00:00"}""";
        Assert.Null(ReportPeriodContext.DescribeFyToDate("EvidenceIntegrity", new DateTime(2026, 4, 1), new DateTime(2026, 7, 1), totals));
        Assert.Null(ReportPeriodContext.DescribeFyToDate("EvidenceIntegrity", null, null, "{}"));
        Assert.Null(ReportPeriodContext.DescribeFyToDate("EvidenceIntegrity", null, null, null));
    }
}
