using Andor.Admin.SharedUi.Components;
using AngleSharp.Dom;
using BlazorBlueprint.Primitives;
using Bunit;
using Microsoft.AspNetCore.Components;
using Moq;

namespace Andor.Admin.SharedUi.Tests;

public sealed class SharedLanguageMenuTests : SharedUiTestContext
{
    private const string CheckIcon = "M20 6L9 17l-5-5";

    // The dropdown content is rendered through a portal, so the menu needs a portal host beside it.
    private IRenderedComponent<IComponent> RenderMenu() => Render((RenderFragment)(builder =>
    {
        builder.OpenComponent<BbPortalHost>(0);
        builder.CloseComponent();
        builder.OpenComponent<SharedLanguageMenu>(1);
        builder.CloseComponent();
    }));

    private IRenderedComponent<IComponent> RenderReadyMenu()
    {
        var cut = RenderMenu();
        cut.WaitForAssertion(() => cut.Find("button").HasAttribute("disabled").Should().BeFalse());
        return cut;
    }

    private static IReadOnlyList<IElement> OpenItems(IRenderedComponent<IComponent> cut)
    {
        cut.Find("button").Click();
        return cut.FindAll("[role=menuitem]");
    }

    [Fact]
    public void Render_DefaultsToEnglishWithTheLanguageLabel()
    {
        var cut = RenderReadyMenu();

        var trigger = cut.Find("button");
        trigger.GetAttribute("aria-label").Should().Be("Common.Language");
        trigger.QuerySelector("span")!.TextContent.Should().Be("EN");
        Text.Language.Should().Be("en");
    }

    [Theory]
    [InlineData("pt-BR", "PT")]
    [InlineData("de", "DE")]
    [InlineData("en", "EN")]
    public void Render_RestoresTheStoredLanguage(string stored, string expectedCode)
    {
        LanguageJs.Setup<string>("restoreLanguage").SetResult(stored);

        var cut = RenderReadyMenu();

        Text.Language.Should().Be(stored);
        cut.Find("button span").TextContent.Should().Be(expectedCode);
    }

    [Fact]
    public void Open_ListsTheThreeLanguagesAndChecksTheCurrentOne()
    {
        LanguageJs.Setup<string>("restoreLanguage").SetResult("de");
        var cut = RenderReadyMenu();

        var items = OpenItems(cut);

        items.Select(i => i.TextContent.Trim()).Should().Equal("English", "Português (Brasil)", "Deutsch");
        items.Select(i => i.QuerySelector("path")!.GetAttribute("d") == CheckIcon).Should()
            .Equal(false, false, true);
    }

    [Fact]
    public void SelectingALanguage_SavesItAndSwitchesTheText()
    {
        var cut = RenderReadyMenu();
        var items = OpenItems(cut);

        items[1].Click();

        LanguageJs.Invocations["saveLanguage"].Should().ContainSingle()
            .Which.Arguments.Should().Equal("pt-BR");
        Text.Language.Should().Be("pt-BR");
        cut.WaitForAssertion(() => cut.Find("button span").TextContent.Should().Be("PT"));
    }

    [Fact]
    public void SelectingALanguage_RaisesChangedOnTheSharedText()
    {
        var cut = RenderReadyMenu();
        var items = OpenItems(cut);
        var raised = 0;
        Text.Changed += () => raised++;

        items[2].Click();

        raised.Should().Be(1);
        Text.Language.Should().Be("de");
    }

    [Fact]
    public async Task Dispose_WhenTheCircuitIsGone_DoesNotThrow()
    {
        var module = UseDisconnectedCircuit("pt-BR");
        _ = RenderMenu();

        var act = async () => await DisposeComponentsAsync();

        await act.Should().NotThrowAsync();
        module.Verify(m => m.DisposeAsync(), Times.Once);
    }

    [Fact]
    public async Task Dispose_StopsListeningToLanguageChanges()
    {
        _ = RenderReadyMenu();
        await DisposeComponentsAsync();
        var before = Localizer.Invocations.Count;

        Text.SetLanguage("de");

        Localizer.Invocations.Count.Should().Be(before);
    }
}
