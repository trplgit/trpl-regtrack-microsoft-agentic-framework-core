using Insights.Domain;

namespace Insights.UnitTests;

public class ComplianceTypeScopeTests
{
    [Theory]
    [InlineData("Internal", true)]
    [InlineData("Risk", false)]
    [InlineData("Location", false)]
    [InlineData(null, false)]
    public void OnlyInternalIsKeptAwayFromTheStatutoryLookupTable(string? dimension, bool expected) =>
        Assert.Equal(expected, ComplianceTypeScope.IsInternalOnly(dimension));

    [Fact]
    public void NotesTheReaderDoesNotWant_AreDropped_AndEveryOtherNoteIsKept()
    {
        var window = new DataQualityNote { Issue = "window", Detail = "a" };
        var untagged = new DataQualityNote { Issue = "nature_untagged", Detail = "b" };
        var types = new DataQualityNote { Issue = "compliance_types", Detail = "Internal is not included." };

        Assert.Equal([window, untagged], ComplianceTypeScope.ForTheReader([window, types, Note("flow_metric_drift"), Note("penalty_pending"), Note("penalty_other"), untagged]));
    }

    private static DataQualityNote Note(string issue) => new() { Issue = issue, Detail = "x" };
}
