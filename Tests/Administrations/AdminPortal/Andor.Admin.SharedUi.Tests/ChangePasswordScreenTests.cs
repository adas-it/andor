using Andor.Admin.SharedUi.Components;
using Bunit;
using Moq;

namespace Andor.Admin.SharedUi.Tests;

public sealed class ChangePasswordScreenTests : SharedUiTestContext
{
    private const string FocusCall = "Blazor._internal.domWrapper.focus";

    private IRenderedComponent<ChangePasswordScreen> RenderScreen(
        Action<ComponentParameterCollectionBuilder<ChangePasswordScreen>>? configure = null, string? returnUrl = "/home")
    {
        var cut = Render<ChangePasswordScreen>(p =>
        {
            p.Add(s => s.SubmitUrl, "/account/change-password")
                .Add(s => s.ReturnUrl, returnUrl)
                .Add(s => s.AntiForgeryToken, "token-9");
            configure?.Invoke(p);
        });
        cut.WaitForAssertion(() =>
            cut.Find("[data-change-password-ready]").GetAttribute("data-change-password-ready").Should().Be("true"));
        return cut;
    }

    private static string[] RuleTexts(IRenderedComponent<ChangePasswordScreen> cut) =>
        cut.FindAll("#change-password-rules li").Select(li => li.TextContent.Trim()).ToArray();

    [Fact]
    public void Render_Voluntary_ShowsTheCurrentPasswordFieldAndTheRegularTitle()
    {
        var cut = RenderScreen();

        cut.Find("#change-password-title").TextContent.Trim().Should().Be("ChangePassword.Title");
        cut.Find("#change-password-current").GetAttribute("autocomplete").Should().Be("current-password");
        cut.Markup.Should().Contain("ChangePassword.Description").And.NotContain("ChangePassword.ForcedDescription");
    }

    [Fact]
    public void Render_Forced_HidesTheCurrentPasswordFieldAndUsesTheForcedCopy()
    {
        var cut = RenderScreen(p => p.Add(s => s.Forced, true));

        cut.FindAll("#change-password-current").Should().BeEmpty();
        cut.Find("#change-password-title").TextContent.Trim().Should().Be("ChangePassword.ForcedTitle");
        cut.Markup.Should().Contain("ChangePassword.ForcedDescription");
    }

    [Fact]
    public void Form_PostsToTheSubmitUrlWithTokenAndReturnUrl()
    {
        var cut = RenderScreen();

        var form = cut.Find("form");
        form.GetAttribute("method").Should().Be("post");
        form.GetAttribute("action").Should().Be("/account/change-password");
        form.QuerySelector("input[name=__RequestVerificationToken]")!.GetAttribute("value").Should().Be("token-9");
        form.QuerySelector("input[name=returnUrl]")!.GetAttribute("value").Should().Be("/home");
        form.HasAttribute("aria-describedby").Should().BeFalse();
        cut.Find("#change-password-new").GetAttribute("maxlength").Should().Be("1024");
        cut.Find("#change-password-confirm").HasAttribute("required").Should().BeTrue();
    }

    [Theory]
    [InlineData("CurrentPasswordIncorrect", "ChangePassword.Error.CurrentPasswordIncorrect")]
    [InlineData("AccountLocked", "ChangePassword.Error.AccountLocked")]
    [InlineData("PasswordReused", "ChangePassword.Error.PasswordReused")]
    [InlineData("Policy", "ChangePassword.Error.Policy")]
    [InlineData("PasswordRequired", "ChangePassword.Error.PasswordRequired")]
    [InlineData("PasswordMismatch", "ChangePassword.Error.PasswordMismatch")]
    [InlineData("SomethingElse", "ChangePassword.Error.Failed")]
    public void ErrorCode_ShowsTheMatchingMessageAndLinksItToTheForm(string code, string expectedKey)
    {
        var cut = RenderScreen(p => p.Add(s => s.ErrorCode, code));

        var error = cut.Find("#change-password-error");
        error.TextContent.Trim().Should().Be(expectedKey);
        error.GetAttribute("role").Should().Be("alert");
        cut.Find("form").GetAttribute("aria-describedby").Should().Be("change-password-error");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void NoErrorCode_ShowsNoError(string? code)
    {
        var cut = RenderScreen(p => p.Add(s => s.ErrorCode, code));

        cut.FindAll("#change-password-error").Should().BeEmpty();
    }

    [Fact]
    public void ErrorCode_MovesFocusToTheMessageAfterTheFirstRender()
    {
        _ = RenderScreen(p => p.Add(s => s.ErrorCode, "Policy"));

        JSInterop.Invocations.Count(i => i.Identifier == FocusCall).Should().Be(1);
    }

    [Fact]
    public void NoErrorCode_DoesNotMoveFocusToAMessage()
    {
        _ = RenderScreen();

        JSInterop.Invocations.Should().NotContain(i => i.Identifier == FocusCall);
    }

    [Fact]
    public void Succeeded_WithReturnUrl_ShowsTheStatusAndAContinueLinkInsteadOfTheForm()
    {
        var cut = RenderScreen(p => p.Add(s => s.Succeeded, true));

        cut.Find("#change-password-status").TextContent.Trim().Should().Be("ChangePassword.Succeeded");
        var link = cut.Find("a[href='/home']");
        link.TextContent.Should().Contain("ChangePassword.Continue");
        cut.FindAll("form").Should().BeEmpty();
        cut.Markup.Should().NotContain("ChangePassword.CloseHint");
        JSInterop.Invocations.Count(i => i.Identifier == FocusCall).Should().Be(1);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Succeeded_WithoutReturnUrl_ShowsTheCloseHint(string? returnUrl)
    {
        var cut = RenderScreen(p => p.Add(s => s.Succeeded, true), returnUrl);

        cut.Markup.Should().Contain("ChangePassword.CloseHint");
        cut.FindAll("a").Should().BeEmpty();
    }

    [Fact]
    public void Rules_WithNoRequirements_ListOnlyMatchAndHistory()
    {
        var cut = RenderScreen();

        RuleTexts(cut).Should().Equal("○ ChangePassword.RuleMatch", "ChangePassword.RuleHistory");
    }

    [Fact]
    public void Rules_WithRequirements_ListEveryRuleAsPending()
    {
        var cut = RenderScreen(p => p.Add(s => s.MinimumPasswordLength, 8).Add(s => s.RequireStrongPassword, true));

        RuleTexts(cut).Should().Equal(
            "○ ChangePassword.RuleMinimumLength[8]",
            "○ ChangePassword.RuleUpperLower",
            "○ ChangePassword.RuleNumber",
            "○ ChangePassword.RuleSymbol",
            "○ ChangePassword.RuleMatch",
            "ChangePassword.RuleHistory");
        cut.FindAll("#change-password-rules li").Take(5).Select(li => li.ClassList.Single()).Should()
            .AllBe("text-muted-foreground");
    }

    [Fact]
    public async Task Typing_AStrongMatchingPassword_TicksEveryRule()
    {
        var cut = RenderScreen(p => p.Add(s => s.Forced, true)
            .Add(s => s.MinimumPasswordLength, 8).Add(s => s.RequireStrongPassword, true));

        await TypeAsync(cut, 0, "Abcdef1!x");
        await TypeAsync(cut, 1, "Abcdef1!x");

        RuleTexts(cut).Take(5).Should().OnlyContain(rule => rule.StartsWith("✓"));
        cut.FindAll("#change-password-rules li").Take(5).Select(li => li.ClassList.Single()).Should()
            .AllBe("text-primary");
    }

    // Marks, in order: minimum length, upper and lower case, number, symbol (✓ = met, ○ = pending).
    [Theory]
    [InlineData("abcdefgh", "✓○○○")]
    [InlineData("ABCDEFGH", "✓○○○")]
    [InlineData("Abcdefgh", "✓✓○○")]
    [InlineData("Abcdefg1", "✓✓✓○")]
    [InlineData("Abcdef1!", "✓✓✓✓")]
    [InlineData("abc", "○○○○")]
    public async Task Typing_APassword_TicksOnlyTheRulesItMeets(string password, string expectedMarks)
    {
        var cut = RenderScreen(p => p.Add(s => s.Forced, true)
            .Add(s => s.MinimumPasswordLength, 8).Add(s => s.RequireStrongPassword, true));

        await TypeAsync(cut, 0, password);

        string.Concat(RuleTexts(cut).Take(4).Select(rule => rule[0])).Should().Be(expectedMarks);
    }

    [Fact]
    public async Task Typing_MismatchedConfirmation_KeepsTheMatchRulePending()
    {
        var cut = RenderScreen(p => p.Add(s => s.Forced, true));

        await TypeAsync(cut, 0, "one");
        await TypeAsync(cut, 1, "two");
        RuleTexts(cut)[0].Should().StartWith("○");

        await TypeAsync(cut, 1, "one");
        RuleTexts(cut)[0].Should().StartWith("✓");
    }

    [Fact]
    public async Task Typing_CountsEmojiAsASingleCharacterForTheMinimumLength()
    {
        var cut = RenderScreen(p => p.Add(s => s.Forced, true).Add(s => s.MinimumPasswordLength, 3));

        await TypeAsync(cut, 0, "😀😀");
        RuleTexts(cut)[0].Should().StartWith("○");

        await TypeAsync(cut, 0, "😀😀😀");
        RuleTexts(cut)[0].Should().StartWith("✓");
    }

    [Fact]
    public void Toggle_ShowsAndHidesAllThePasswordFields()
    {
        var cut = RenderScreen();
        string[] ids = ["#change-password-current", "#change-password-new", "#change-password-confirm"];
        ids.Select(id => cut.Find(id).GetAttribute("type")).Should().AllBe("password");
        var toggle = cut.Find("button[aria-controls=change-password-new]");
        toggle.GetAttribute("aria-label").Should().Be("SignIn.ShowPassword");

        toggle.Click();

        ids.Select(id => cut.Find(id).GetAttribute("type")).Should().AllBe("text");
        cut.Find("button[aria-controls=change-password-new]").GetAttribute("aria-label").Should().Be("SignIn.HidePassword");
        cut.Find("button[aria-controls=change-password-new]").GetAttribute("aria-pressed").Should().Be("true");
    }

    [Fact]
    public void SkipLink_MovesFocusToTheMainLandmark()
    {
        var cut = RenderScreen();

        cut.FindAll("button").First(b => b.TextContent.Contains("Common.SkipToContent")).Click();

        JSInterop.Invocations.Count(i => i.Identifier == FocusCall).Should().Be(1);
    }

    [Fact]
    public void FirstRender_RestoresTheStoredLanguage()
    {
        LanguageJs.Setup<string>("restoreLanguage").SetResult("pt-BR");

        _ = RenderScreen();

        Text.Language.Should().Be("pt-BR");
    }

    [Fact]
    public async Task Dispose_ResetsTheDocumentLanguage()
    {
        _ = RenderScreen();

        await DisposeComponentsAsync();

        LanguageJs.Invocations["resetDocumentLanguage"].Should().ContainSingle();
    }

    [Fact]
    public async Task Dispose_WhenTheCircuitIsGone_DoesNotThrow()
    {
        var module = UseDisconnectedCircuit();
        _ = RenderScreen();

        var act = async () => await DisposeComponentsAsync();

        await act.Should().NotThrowAsync();
        module.Verify(m => m.DisposeAsync(), Times.Exactly(2));
    }

    [Fact]
    public void LanguageChange_RerendersTheText()
    {
        var cut = RenderScreen();
        var before = Localizer.Invocations.Count;

        cut.InvokeAsync(() => Text.SetLanguage("de"));

        cut.WaitForAssertion(() => Localizer.Invocations.Count.Should().BeGreaterThan(before));
    }
}
