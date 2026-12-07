using Andor.Admin.SharedUi.Components.Layout;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace Andor.Admin.SharedUi.Tests;

public sealed class PublicLayoutTests : SharedUiTestContext
{
    private IRenderedComponent<PublicLayout> RenderLayout() =>
        Render<PublicLayout>(parameters => parameters.Add(l => l.Body, (RenderFragment)(b => b.AddMarkupContent(0, "<p id=\"page\">page body</p>"))));

    [Fact]
    public void Render_ShowsTheBodyInsideTheLayout()
    {
        var cut = RenderLayout();

        cut.Find("#page").TextContent.Should().Be("page body");
    }

    [Fact]
    public void Render_HasTheUnhandledErrorBannerWithAReloadLink()
    {
        var cut = RenderLayout();

        var banner = cut.Find("#blazor-error-ui");
        banner.GetAttribute("role").Should().Be("alert");
        banner.TextContent.Should().Contain("Common.UnhandledError");
        var reload = banner.QuerySelector("a.reload");
        reload!.GetAttribute("href").Should().Be("login");
        reload.TextContent.Should().Be("Common.Reload");
    }

    [Fact]
    public void LanguageChange_RerendersTheBanner()
    {
        var cut = RenderLayout();
        var before = Localizer.Invocations.Count;

        cut.InvokeAsync(() => Text.SetLanguage("pt-BR"));

        cut.WaitForAssertion(() => Localizer.Invocations.Count.Should().BeGreaterThan(before));
    }

    [Fact]
    public async Task Dispose_StopsListeningToLanguageChanges()
    {
        _ = RenderLayout();
        await DisposeComponentsAsync();
        var before = Localizer.Invocations.Count;

        Text.SetLanguage("de");

        Localizer.Invocations.Count.Should().Be(before);
    }
}
