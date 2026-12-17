using Insights.Agents;
using Insights.Domain;

namespace Insights.UnitTests;

public class ComplianceTypeScopeTests
{
    [Theory]
    [InlineData("Risk")]
    [InlineData("Nature")]
    [InlineData("TimelinessFY")]
    [InlineData("ForwardPipeline")]
    [InlineData("EvidenceIntegrity")]
    [InlineData("ForwardRisk")]
    [InlineData("CoverageGaps")]
    public void Header_NamesTheFourTypes(string dimension) =>
        Assert.Equal("P \u00b7 " + ComplianceTypeScope.AllFourLabel, ReportPeriodContext.WithComplianceTypes(dimension, "P"));

    [Theory]
    [InlineData("Event")]
    [InlineData("Location")]
    [InlineData(null)]
    public void Header_IsUnchangedForEveryOtherDimension(string? dimension) =>
        Assert.Equal("P", ReportPeriodContext.WithComplianceTypes(dimension, "P"));

    [Fact]
    public void Header_InternalNamesOnlyTheInternalTypes()
    {
        Assert.Equal("P \u00b7 Internal and Internal Checklist", ReportPeriodContext.WithComplianceTypes("Internal", "P"));
        Assert.False(ComplianceTypeScope.CountsAllFour("Internal"));
    }

    [Theory]
    [InlineData("Internal", true)]
    [InlineData("Risk", false)]
    [InlineData("Location", false)]
    [InlineData(null, false)]
    public void OnlyInternalIsKeptAwayFromTheStatutoryLookupTable(string? dimension, bool expected) =>
        Assert.Equal(expected, ComplianceTypeScope.IsInternalOnly(dimension));

    [Fact]
    public void Header_StaysEmptyWithoutAPeriod() =>
        Assert.Null(ReportPeriodContext.WithComplianceTypes("Risk", null));

    [Fact]
    public void TypesNote_IsDropped_AndEveryOtherNoteIsKept()
    {
        var window = new DataQualityNote { Issue = "window", Detail = "a" };
        var untagged = new DataQualityNote { Issue = "nature_untagged", Detail = "b" };
        var types = new DataQualityNote { Issue = "compliance_types", Detail = "Internal is not included." };

        Assert.Equal([window, untagged], ComplianceTypeScope.WithoutTypesNote([window, types, untagged]));
    }
}
