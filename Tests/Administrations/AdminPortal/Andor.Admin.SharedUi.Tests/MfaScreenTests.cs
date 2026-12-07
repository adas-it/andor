using Andor.Admin.SharedUi.Components;
using Bunit;
using Moq;

namespace Andor.Admin.SharedUi.Tests;

public sealed class MfaScreenTests : SharedUiTestContext
{
    private const string FocusCall = "Blazor._internal.domWrapper.focus";

    private IRenderedComponent<MfaScreen> RenderScreen(Action<ComponentParameterCollectionBuilder<MfaScreen>>? configure = null) =>
        Render<MfaScreen>(p =>
        {
            p.Add(s => s.SubmitUrl, "/account/mfa")
                .Add(s => s.AntiForgeryToken, "token-3");
            configure?.Invoke(p);
        });

    [Fact]
    public void Verify_ShowsTheCodeFormWithTheAuthenticatorCopy()
    {
        var cut = RenderScreen();

        cut.Find("#mfa-title").TextContent.Should().Be("Mfa.VerifyTitle");
        cut.Find("#mfa-description").TextContent.Should().Be("Mfa.VerifyDescription");
        var form = cut.Find("form");
        form.GetAttribute("method").Should().Be("post");
        form.GetAttribute("action").Should().Be("/account/mfa");
        form.GetAttribute("aria-describedby").Should().Be("mfa-description");
        form.QuerySelector("input[name=__RequestVerificationToken]")!.GetAttribute("value").Should().Be("token-3");
        cut.FindComponents<MfaCodeInput>().Should().ContainSingle();
        cut.Find("button[type=submit]").TextContent.Trim().Should().Be("Mfa.VerifyButton");
    }

    [Fact]
    public void Verify_CancelLinkPointsToTheSignInUrl()
    {
        var cut = RenderScreen(p => p.Add(s => s.SignInUrl, "/custom/login"));

        cut.Find("a[href='/custom/login']").TextContent.Should().Contain("Mfa.Cancel");
    }

    [Fact]
    public void Verify_CancelLinkDefaultsToTheAccountLogin()
    {
        var cut = RenderScreen();

        cut.FindAll("a").Should().Contain(a => a.GetAttribute("href") == "account/login");
    }

    [Fact]
    public void Verify_WithAnError_ShowsItAndLinksItToTheForm()
    {
        var cut = RenderScreen(p => p.Add(s => s.ErrorCode, "InvalidCode"));

        var error = cut.Find("#mfa-error");
        error.TextContent.Trim().Should().Be("Mfa.InvalidCode");
        error.GetAttribute("role").Should().Be("alert");
        cut.Find("form").GetAttribute("aria-describedby").Should().Be("mfa-description mfa-error");
        JSInterop.Invocations.Count(i => i.Identifier == FocusCall).Should().Be(1);
    }

    [Fact]
    public void Verify_WithoutAnError_ShowsNoErrorAndDoesNotMoveFocus()
    {
        var cut = RenderScreen();

        cut.FindAll("#mfa-error").Should().BeEmpty();
        JSInterop.Invocations.Should().NotContain(i => i.Identifier == FocusCall);
    }

    [Fact]
    public void RecoveryToggle_SwitchesToTheRecoveryCodeFieldAndBack()
    {
        var cut = RenderScreen();
        var toggle = cut.FindAll("button[type=button]").Single(b => b.TextContent.Contains("Mfa.UseRecoveryCode"));

        toggle.Click();

        cut.FindComponents<MfaCodeInput>().Should().BeEmpty();
        var recovery = cut.Find("#mfa-recovery-code");
        recovery.GetAttribute("name").Should().Be("code");
        recovery.GetAttribute("maxlength").Should().Be("32");
        cut.Find("#mfa-description").TextContent.Should().Be("Mfa.RecoveryCodeDescription");
        cut.Find("label[for=mfa-recovery-code]").TextContent.Should().Be("Mfa.RecoveryCodeLabel");
        JSInterop.Invocations.Count(i => i.Identifier == FocusCall).Should().Be(1, "the new field receives focus");

        cut.FindAll("button[type=button]").Single(b => b.TextContent.Contains("Mfa.UseAuthenticator")).Click();

        cut.FindAll("#mfa-recovery-code").Should().BeEmpty();
        cut.FindComponents<MfaCodeInput>().Should().ContainSingle();
        cut.Find("#mfa-description").TextContent.Should().Be("Mfa.VerifyDescription");
        JSInterop.Invocations.Count(i => i.Identifier == FocusCall).Should().Be(1, "switching back does not steal focus");
    }

    [Fact]
    public void Enrollment_ShowsTheSecretAndProvisioningUri()
    {
        var cut = RenderScreen(p => p.Add(s => s.IsEnrollment, true)
            .Add(s => s.Secret, "JBSWY3DPEHPK3PXP")
            .Add(s => s.ProvisioningUri, "otpauth://totp/Andor:alice?secret=JBSWY3DPEHPK3PXP"));

        cut.Find("#mfa-title").TextContent.Should().Be("Mfa.SetupTitle");
        cut.Find("code.block.break-all").TextContent.Should().Be("JBSWY3DPEHPK3PXP");
        cut.Find("details code").TextContent.Should().Be("otpauth://totp/Andor:alice?secret=JBSWY3DPEHPK3PXP");
        cut.Find("button[type=submit]").TextContent.Trim().Should().Be("Mfa.ConfirmButton");
        cut.FindComponents<MfaCodeInput>().Should().ContainSingle();
        cut.FindAll("#mfa-error").Should().BeEmpty();
    }

    [Fact]
    public void Enrollment_WithAnError_ShowsTheEnrollmentMessageAndFocusesIt()
    {
        var cut = RenderScreen(p => p.Add(s => s.IsEnrollment, true).Add(s => s.ErrorCode, "x"));

        cut.Find("[role=alert]").TextContent.Trim().Should().Be("Mfa.EnrollmentInvalid");
        JSInterop.Invocations.Count(i => i.Identifier == FocusCall).Should().Be(1);
    }

    [Fact]
    public void Recovery_ListsTheCodesAndContinuesToTheReturnUrl()
    {
        var cut = RenderScreen(p => p.Add(s => s.IsRecovery, true)
            .Add(s => s.ReturnUrl, "/after")
            .Add(s => s.RecoveryCodes, ["aaaa-1111", "bbbb-2222"]));

        cut.Find("#mfa-title").TextContent.Should().Be("Mfa.RecoveryTitle");
        cut.FindAll("li code").Select(c => c.TextContent).Should().Equal("aaaa-1111", "bbbb-2222");
        var link = cut.Find("a[href='/after']");
        link.TextContent.Should().Contain("Mfa.Continue");
        cut.FindAll("form").Should().BeEmpty();
    }

    [Fact]
    public void Recovery_TakesPrecedenceOverEnrollment()
    {
        var cut = RenderScreen(p => p.Add(s => s.IsRecovery, true).Add(s => s.IsEnrollment, true));

        cut.Find("#mfa-title").TextContent.Should().Be("Mfa.RecoveryTitle");
    }

    [Fact]
    public void Recovery_WithoutCodesAndWithTheDefaultReturnUrl_LinksToTheRoot()
    {
        var cut = RenderScreen(p => p.Add(s => s.IsRecovery, true));

        cut.FindAll("li code").Should().BeEmpty();
        cut.Find("a[href='/']").Should().NotBeNull();
    }

    [Theory]
    [InlineData("Development", "SignIn.Development")]
    [InlineData("Staging", "SignIn.Staging")]
    [InlineData("Production", "SignIn.Production")]
    [InlineData("Qa", "Qa")]
    public void Footer_ShowsTheEnvironmentAndServer(string environment, string expected)
    {
        Environment.SetupGet(e => e.EnvironmentName).Returns(environment);

        var cut = RenderScreen();

        cut.Find("footer").TextContent.Should().Contain($"SignIn.Environment[{expected}|test-server]");
    }

    [Fact]
    public void FirstRender_RestoresTheStoredLanguage()
    {
        LanguageJs.Setup<string>("restoreLanguage").SetResult("de");

        _ = RenderScreen();

        Text.Language.Should().Be("de");
    }

    [Fact]
    public void LanguageChange_RerendersTheText()
    {
        var cut = RenderScreen();
        var before = Localizer.Invocations.Count;

        cut.InvokeAsync(() => Text.SetLanguage("pt-BR"));

        cut.WaitForAssertion(() => Localizer.Invocations.Count.Should().BeGreaterThan(before));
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
        module.Verify(m => m.DisposeAsync(), Times.AtLeastOnce);
    }
}
