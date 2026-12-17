using System.Text.RegularExpressions;
using Insights.Presentation;

namespace Insights.UnitTests;

public sealed class ScrolledTooltipInjectorTests
{
    private const string Page =
        "<html><head><style>.tip{position:absolute}</style></head><body><div class=\"tip\"></div><script>draw();</script></body></html>";

    [Fact]
    public void PageWithATooltip_GetsTheScriptAfterItsOwn() =>
        Assert.Contains("draw();</script>" + ScrolledTooltipInjector.Script + "</body>", ScrolledTooltipInjector.Inject(Page));

    [Fact]
    public void RunningTwice_AddsItOnce()
    {
        var once = ScrolledTooltipInjector.Inject(Page);

        Assert.Equal(once, ScrolledTooltipInjector.Inject(once));
    }

    [Theory]
    [InlineData("<html><body><p>No tooltip</p></body></html>")]
    [InlineData("<style>.tip{position:absolute}</style>")]
    public void NoTooltipOrNoBody_IsUnchanged(string html) =>
        Assert.Equal(html, ScrolledTooltipInjector.Inject(html));

    [Fact]
    public void Script_HasNoLessThanThatTheSanitizerWouldTakeForATag() =>
        Assert.DoesNotMatch(new Regex(@"<(?!/?script)"), ScrolledTooltipInjector.Script);
}
