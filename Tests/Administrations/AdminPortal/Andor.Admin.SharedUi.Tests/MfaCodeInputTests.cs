using Andor.Admin.SharedUi.Components;
using Bunit;
using Moq;

namespace Andor.Admin.SharedUi.Tests;

public sealed class MfaCodeInputTests : SharedUiTestContext
{
    [Fact]
    public void Render_ShowsTheSixDigitCodeFallbackInput()
    {
        var cut = Render<MfaCodeInput>();

        var input = cut.Find("input#mfa-code");
        input.GetAttribute("name").Should().Be("code");
        input.GetAttribute("maxlength").Should().Be("6");
        input.GetAttribute("pattern").Should().Be("[0-9]{6}");
        input.GetAttribute("autocomplete").Should().Be("one-time-code");
        cut.Find("label[for=mfa-code]").TextContent.Should().Be("Mfa.CodeLabel");
    }

    [Fact]
    public void Render_ProvidesSixLabelledDigitBoxes()
    {
        var cut = Render<MfaCodeInput>();

        var digits = cut.FindAll("input[data-otp-digit]");
        digits.Select(d => d.GetAttribute("aria-label")).Should()
            .Equal(Enumerable.Range(1, 6).Select(i => $"Mfa.DigitLabel[{i}]"));
        digits[0].GetAttribute("autocomplete").Should().Be("one-time-code");
        digits.Skip(1).Select(d => d.GetAttribute("autocomplete")).Should().AllBe("off");
        cut.Find("[data-otp-digits]").HasAttribute("hidden").Should().BeTrue();
    }

    [Fact]
    public void Render_InitializesTheScriptOnTheContainerOnce()
    {
        var cut = Render<MfaCodeInput>();

        var calls = MfaJs.Invocations["initialize"].ToList();
        calls.Should().ContainSingle();
        cut.Render();
        MfaJs.Invocations["initialize"].Should().ContainSingle("only the first render wires the script");
    }

    [Fact]
    public void LanguageChange_RerendersTheLabels()
    {
        var cut = Render<MfaCodeInput>();
        var before = Localizer.Invocations.Count;

        cut.InvokeAsync(() => Text.SetLanguage("de"));

        cut.WaitForAssertion(() => Localizer.Invocations.Count.Should().BeGreaterThan(before));
    }

    [Fact]
    public async Task Dispose_StopsListeningToLanguageChanges()
    {
        _ = Render<MfaCodeInput>();
        await DisposeComponentsAsync();
        var before = Localizer.Invocations.Count;

        Text.SetLanguage("pt-BR");

        Localizer.Invocations.Count.Should().Be(before);
    }

    [Fact]
    public async Task Dispose_WhenTheCircuitIsGone_DoesNotThrow()
    {
        var module = UseDisconnectedCircuit();
        _ = Render<MfaCodeInput>();

        var act = async () => await DisposeComponentsAsync();

        await act.Should().NotThrowAsync();
        module.Verify(m => m.DisposeAsync(), Times.Once);
    }
}
