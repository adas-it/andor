using Andor.Admin.SharedUi.Localization;
using Andor.Admin.SharedUi.SignIn;
using BlazorBlueprint.Components;
using System.Reflection;
using Bunit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using Moq;

namespace Andor.Admin.SharedUi.Tests;

/// <summary>
/// bUnit context wired with the services every SharedUi component injects. Localized text renders as the
/// resource key, followed by the format arguments in brackets, so tests assert on keys and not on translations.
/// </summary>
public abstract class SharedUiTestContext : BunitContext
{
    protected const string LanguageModule = "./_content/Andor.Admin.SharedUi/js/sign-in-language.js";
    protected const string MfaCodeModule = "./_content/Andor.Admin.SharedUi/js/mfa-code.js";

    protected SharedUiTestContext()
    {
        Localizer = new Mock<IStringLocalizer<SignInResources>>();
        Localizer.Setup(l => l[It.IsAny<string>(), It.IsAny<object[]>()])
            .Returns((string name, object[] arguments) => new LocalizedString(
                name, arguments.Length == 0 ? name : $"{name}[{string.Join("|", arguments)}]"));

        Environment = new Mock<IWebHostEnvironment>();
        Environment.SetupGet(e => e.EnvironmentName).Returns("Development");

        Options = new SignInOptions { ServerName = "test-server" };

        Text = new SignInText(Localizer.Object);
        Services.AddSingleton(Text);
        Services.AddSingleton(Environment.Object);
        Services.AddSingleton<IOptions<SignInOptions>>(new OptionsWrapper<SignInOptions>(Options));
        // Both pages and the language menu restore the stored language when they first render.
        LanguageJs = JSInterop.SetupModule(LanguageModule);
        LanguageJs.Setup<string>("restoreLanguage").SetResult("en");
        LanguageJs.SetupVoid("focusSignInError").SetVoidResult();
        LanguageJs.SetupVoid("resetDocumentLanguage").SetVoidResult();
        LanguageJs.SetupVoid("saveLanguage").SetVoidResult();
        MfaJs = JSInterop.SetupModule(MfaCodeModule);
        MfaJs.SetupVoid("initialize").SetVoidResult();
        JSInterop.Mode = JSRuntimeMode.Loose;
        // The Blueprint components used by the pages (dialog, dropdown) need their own services.
        Services.AddBlazorBlueprintComponents();
    }

    protected Mock<IStringLocalizer<SignInResources>> Localizer { get; }

    protected Mock<IWebHostEnvironment> Environment { get; }

    protected SignInOptions Options { get; }

    protected SignInText Text { get; }

    protected BunitJSModuleInterop LanguageJs { get; }

    protected BunitJSModuleInterop MfaJs { get; }

    /// <summary>
    /// Replaces the JS runtime with one whose modules throw <see cref="JSDisconnectedException"/> when disposed,
    /// as happens when the Blazor circuit is already gone. Must be called before rendering.
    /// </summary>
    protected Mock<IJSObjectReference> UseDisconnectedCircuit(string languageToRestore = "en")
    {
        var module = new Mock<IJSObjectReference>();
        module.Setup(m => m.InvokeAsync<string>("restoreLanguage", It.IsAny<object?[]?>()))
            .ReturnsAsync(languageToRestore);
        module.Setup(m => m.DisposeAsync()).Returns(() => throw new JSDisconnectedException("gone"));
        var runtime = new Mock<IJSRuntime>();
        runtime.Setup(r => r.InvokeAsync<IJSObjectReference>("import", It.IsAny<object?[]?>()))
            .ReturnsAsync(module.Object);
        Services.AddSingleton(runtime.Object);
        return module;
    }

    /// <summary>
    /// Types into the n-th <c>BbInput</c> of the page, in render order. The component reads keystrokes through a
    /// JS callback instead of a Blazor <c>oninput</c> handler, so the test calls the same <c>[JSInvokable]</c>
    /// method the browser script calls.
    /// </summary>
    protected async Task TypeAsync<TComponent>(IRenderedComponent<TComponent> cut, int inputIndex, string value)
        where TComponent : IComponent
    {
        var registration = JSInterop.Invocations
            .Where(i => i.Identifier == "textInput.initialize")
            .ElementAt(inputIndex);
        var reference = registration.Arguments[1]!;
        var target = reference.GetType().GetProperty("Value")!.GetValue(reference)!;
        var onInput = target.GetType().GetMethod("JsOnInput", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        await cut.InvokeAsync(() => (Task)onInput.Invoke(target, [value])!);
    }
}
