using Andor.Admin.SharedUi.Components;
using Andor.Admin.SharedUi.SignIn;
using Bunit;
using Moq;

namespace Andor.Admin.SharedUi.Tests;

public sealed class SignInScreenTests : SharedUiTestContext
{
    private static SignInProvider Provider(string key, string name) => new() { Key = key, Name = name };

    private IRenderedComponent<SignInScreen> RenderProviderForm(Action<ComponentParameterCollectionBuilder<SignInScreen>>? extra = null)
    {
        var cut = Render<SignInScreen>(p =>
        {
            p.Add(s => s.IsProviderForm, true)
                .Add(s => s.SubmitUrl, "/account/login")
                .Add(s => s.ReturnUrl, "/back")
                .Add(s => s.AntiForgeryToken, "token-1");
            extra?.Invoke(p);
        });
        cut.WaitForAssertion(() => cut.Find("[data-login-ready]").GetAttribute("data-login-ready").Should().Be("true"));
        return cut;
    }

    [Fact]
    public void Render_ShowsTitleCopyrightAndServerInTheFooter()
    {
        var cut = RenderProviderForm();

        cut.Find("#sign-in-title").TextContent.Should().Be("SignIn.Title");
        cut.Find("footer").TextContent.Should().Contain("SignIn.Environment[SignIn.Development|test-server]");
        cut.Find("footer").TextContent.Should().Contain("App.Copyright[");
    }

    [Theory]
    [InlineData("Development", "SignIn.Development")]
    [InlineData("Staging", "SignIn.Staging")]
    [InlineData("Production", "SignIn.Production")]
    [InlineData("Qa", "Qa")]
    public void Render_ShowsTheEnvironmentName(string environment, string expected)
    {
        Environment.SetupGet(e => e.EnvironmentName).Returns(environment);

        var cut = RenderProviderForm();

        cut.Find("footer").TextContent.Should().Contain($"SignIn.Environment[{expected}|test-server]");
    }

    [Fact]
    public void ProviderForm_PostsCredentialsWithTheAntiForgeryTokenAndReturnUrl()
    {
        var cut = RenderProviderForm();

        var form = cut.Find("form");
        form.GetAttribute("method").Should().Be("post");
        form.GetAttribute("action").Should().Be("/account/login");
        form.QuerySelector("input[name=__RequestVerificationToken]")!.GetAttribute("value").Should().Be("token-1");
        form.QuerySelector("input[name=returnUrl]")!.GetAttribute("value").Should().Be("/back");
        cut.Find("button[type=submit]").HasAttribute("disabled").Should().BeFalse();
        cut.FindAll("#preview-notice").Should().BeEmpty();
    }

    [Fact]
    public void PreviewMode_DisablesSubmitAndShowsTheNotice()
    {
        var cut = Render<SignInScreen>();

        cut.Find("#preview-notice").TextContent.Should().Contain("SignIn.PreviewNotice");
        var form = cut.Find("form");
        form.HasAttribute("method").Should().BeFalse();
        form.HasAttribute("action").Should().BeFalse();
        form.GetAttribute("aria-describedby").Should().Be("preview-notice");
        form.QuerySelector("input[name=__RequestVerificationToken]").Should().BeNull();
        cut.Find("button[type=submit]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void PreviewMode_ListsTheConfiguredProvidersAsDisabledButtons()
    {
        Options.IdentityProviders = ["Contoso", "Fabrikam"];

        var cut = Render<SignInScreen>();

        var buttons = cut.FindAll("form ~ div button");
        buttons.Select(b => b.TextContent.Trim()).Should()
            .Equal("SignIn.Provider[Contoso]", "SignIn.Provider[Fabrikam]");
        buttons.Should().OnlyContain(b => b.HasAttribute("disabled"));
        cut.Markup.Should().Contain("SignIn.OrContinueWith");
    }

    [Fact]
    public void PreviewMode_WithoutConfiguredProviders_HidesTheProviderSection()
    {
        var cut = Render<SignInScreen>();

        cut.Markup.Should().NotContain("SignIn.OrContinueWith");
    }

    [Fact]
    public void ProviderForm_ListsEnabledExternalProvidersAsPostForms()
    {
        var cut = RenderProviderForm(p => p
            .Add(s => s.ExternalSubmitUrl, "/account/external")
            .Add(s => s.ExternalProviders, [Provider("aad", "Entra"), Provider("gh", "GitHub")]));

        var forms = cut.FindAll("form").Skip(1).ToList();
        forms.Should().HaveCount(2);
        forms.Select(f => f.GetAttribute("action")).Should().AllBe("/account/external");
        forms.Select(f => f.QuerySelector("input[name=provider]")!.GetAttribute("value")).Should().Equal("aad", "gh");
        forms.Select(f => f.QuerySelector("input[name=returnUrl]")!.GetAttribute("value")).Should().AllBe("/back");
        forms.Select(f => f.QuerySelector("button")!.TextContent.Trim()).Should()
            .Equal("SignIn.Provider[Entra]", "SignIn.Provider[GitHub]");
    }

    [Fact]
    public void ProviderForm_WithAnEmptyProviderList_DoesNotFallBackToTheConfiguredNames()
    {
        Options.IdentityProviders = ["Contoso"];

        var cut = RenderProviderForm(p => p.Add(s => s.ExternalProviders, []));

        cut.FindAll("form").Should().ContainSingle();
        cut.Markup.Should().NotContain("SignIn.Provider[Contoso]");
    }

    [Fact]
    public void SignInFailed_ShowsTheCredentialErrorAndLinksItToTheForm()
    {
        var cut = RenderProviderForm(p => p.Add(s => s.SignInFailed, true));

        cut.Find("#sign-in-error").TextContent.Should().Contain("SignIn.InvalidCredentials");
        cut.Find("#sign-in-error").GetAttribute("role").Should().Be("alert");
        cut.Find("form").GetAttribute("aria-describedby").Should().Be("sign-in-error");
    }

    [Fact]
    public void ExternalSignInFailed_ShowsTheExternalError()
    {
        var cut = RenderProviderForm(p => p.Add(s => s.ExternalSignInFailed, true));

        cut.Find("#sign-in-error").TextContent.Should().Contain("SignIn.ExternalFailed");
    }

    [Fact]
    public void BothFailures_ShowOnlyTheCredentialError()
    {
        var cut = RenderProviderForm(p => p.Add(s => s.SignInFailed, true).Add(s => s.ExternalSignInFailed, true));

        cut.FindAll("#sign-in-error").Should().ContainSingle()
            .Which.TextContent.Should().Contain("SignIn.InvalidCredentials");
    }

    [Fact]
    public void NoFailure_ShowsNoError()
    {
        var cut = RenderProviderForm();

        cut.FindAll("#sign-in-error").Should().BeEmpty();
        cut.Find("form").HasAttribute("aria-describedby").Should().BeFalse();
    }

    [Fact]
    public void Failure_MovesFocusToTheErrorAfterTheFirstRender()
    {
        _ = RenderProviderForm(p => p.Add(s => s.SignInFailed, true));

        LanguageJs.Invocations["focusSignInError"].Should().ContainSingle();
    }

    [Fact]
    public void NoFailure_DoesNotMoveFocus()
    {
        _ = RenderProviderForm();

        LanguageJs.Invocations.Should().NotContain(i => i.Identifier == "focusSignInError");
    }

    [Fact]
    public void FirstRender_RestoresTheStoredLanguageAndMarksTheScreenReady()
    {
        LanguageJs.Setup<string>("restoreLanguage").SetResult("de");

        var cut = RenderProviderForm();

        Text.Language.Should().Be("de");
        cut.Find("[data-login-ready]").GetAttribute("data-login-ready").Should().Be("true");
    }

    [Fact]
    public void InitialUsername_PrefillsTheUsernameField()
    {
        var cut = RenderProviderForm(p => p.Add(s => s.InitialUsername, "alice"));

        cut.Find("#sign-in-username").GetAttribute("value").Should().Be("alice");
    }

    [Fact]
    public async Task TypingInTheFields_KeepsTheValuesAcrossRenders()
    {
        var cut = RenderProviderForm();

        await TypeAsync(cut, 0, "bob");
        await TypeAsync(cut, 1, "s3cret");
        cut.Find("button[aria-controls=sign-in-password]").Click();

        cut.Find("#sign-in-username").GetAttribute("value").Should().Be("bob");
        cut.Find("#sign-in-password").GetAttribute("value").Should().Be("s3cret");
    }

    [Fact]
    public void PasswordToggle_RevealsAndHidesThePassword()
    {
        var cut = RenderProviderForm();
        cut.Find("#sign-in-password").GetAttribute("type").Should().Be("password");
        var toggle = cut.Find("button[aria-controls=sign-in-password]");
        toggle.GetAttribute("aria-label").Should().Be("SignIn.ShowPassword");
        toggle.GetAttribute("aria-pressed").Should().Be("false");

        toggle.Click();

        cut.Find("#sign-in-password").GetAttribute("type").Should().Be("text");
        var pressed = cut.Find("button[aria-controls=sign-in-password]");
        pressed.GetAttribute("aria-label").Should().Be("SignIn.HidePassword");
        pressed.GetAttribute("aria-pressed").Should().Be("true");

        pressed.Click();

        cut.Find("#sign-in-password").GetAttribute("type").Should().Be("password");
    }

    [Fact]
    public void ForgotPassword_IsDisabledWithAnExplanation()
    {
        var cut = RenderProviderForm();

        var forgot = cut.FindAll("button").Single(b => b.TextContent.Contains("SignIn.ForgotPassword"));
        forgot.HasAttribute("disabled").Should().BeTrue();
        forgot.GetAttribute("title").Should().Be("SignIn.PasswordResetUnavailable");
    }

    [Fact]
    public void SkipLink_MovesFocusToTheMainLandmark()
    {
        var cut = RenderProviderForm();

        cut.FindAll("button").First(b => b.TextContent.Contains("Common.SkipToContent")).Click();

        JSInterop.Invocations.Should().Contain(i => i.Identifier == "Blazor._internal.domWrapper.focus");
    }

    [Fact]
    public void LanguageChange_RerendersTheText()
    {
        var cut = RenderProviderForm();
        var before = Localizer.Invocations.Count;

        cut.InvokeAsync(() => Text.SetLanguage("pt-BR"));

        cut.WaitForAssertion(() => Localizer.Invocations.Count.Should().BeGreaterThan(before));
    }

    [Fact]
    public async Task Dispose_ResetsTheDocumentLanguage()
    {
        _ = RenderProviderForm();

        await DisposeComponentsAsync();

        LanguageJs.Invocations["resetDocumentLanguage"].Should().ContainSingle();
    }

    [Fact]
    public async Task Dispose_WhenTheCircuitIsGone_DoesNotThrow()
    {
        var module = UseDisconnectedCircuit();
        _ = RenderProviderForm();

        var act = async () => await DisposeComponentsAsync();

        await act.Should().NotThrowAsync();
        module.Verify(m => m.DisposeAsync(), Times.Exactly(2));
    }
}
