using Insights.Presentation;

namespace Insights.UnitTests;

public sealed class PopupTextCssInjectorTests
{
    private const string Page =
        "<html><head><style>.hr-panel{position:fixed}</style></head><body><h1>Up <span class=\"hr-panel\">x</span></h1></body></html>";

    [Fact]
    public void PageWithAPopup_GetsTheResetAfterItsOwnStyles()
    {
        var html = PopupTextCssInjector.Inject(Page);

        Assert.Contains("</style>" + PopupTextCssInjector.Style + "</head>", html);
    }

    [Fact]
    public void RunningTwice_AddsItOnce()
    {
        var once = PopupTextCssInjector.Inject(Page);

        Assert.Equal(once, PopupTextCssInjector.Inject(once));
    }

    [Theory]
    [InlineData("<html><head></head><body><p>No pop-up</p></body></html>")]
    [InlineData("<span class=\"hr-panel\">no head</span>")]
    public void NoPopupOrNoHead_IsUnchanged(string html) =>
        Assert.Equal(html, PopupTextCssInjector.Inject(html));
}
