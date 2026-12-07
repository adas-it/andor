using Andor.Admin.SharedUi.Components.Ui;
using Andor.Admin.SharedUi.Localization;
using Andor.Admin.SharedUi.SignIn;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Andor.Admin.SharedUi.Tests;

public sealed class SharedUiExtensionsTests
{
    private static ServiceProvider Build(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddSharedUi();
        return services.BuildServiceProvider();
    }

    [Fact]
    public void AddSharedUi_NullServices_Throws()
    {
        IServiceCollection? services = null;

        var act = () => services!.AddSharedUi();

        act.Should().Throw<ArgumentNullException>().WithParameterName("services");
    }

    [Fact]
    public void AddSharedUi_RegistersSignInTextAsScoped()
    {
        using var provider = Build(new() { ["SignIn:ServerName"] = "srv" });

        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var inFirst = first.ServiceProvider.GetRequiredService<SignInText>();

        inFirst.Should().BeSameAs(first.ServiceProvider.GetRequiredService<SignInText>());
        inFirst.Should().NotBeSameAs(second.ServiceProvider.GetRequiredService<SignInText>());
    }

    [Fact]
    public void AddSharedUi_BindsTheSignInSection()
    {
        using var provider = Build(new()
        {
            ["SignIn:ServerName"] = "srv-01",
            ["SignIn:IdentityProviders:0"] = "Contoso",
            ["SignIn:IdentityProviders:1"] = "Fabrikam",
        });

        var options = provider.GetRequiredService<IOptions<SignInOptions>>().Value;

        options.ServerName.Should().Be("srv-01");
        options.IdentityProviders.Should().Equal("Contoso", "Fabrikam");
    }

    [Fact]
    public void AddSharedUi_WithoutConfiguration_UsesTheDefaults()
    {
        using var provider = Build([]);

        var options = provider.GetRequiredService<IOptions<SignInOptions>>().Value;

        options.ServerName.Should().Be("localhost");
        options.IdentityProviders.Should().BeEmpty();
    }

    [Fact]
    public void AddSharedUi_BlankServerName_FailsValidation()
    {
        using var provider = Build(new() { ["SignIn:ServerName"] = " " });

        var act = () => provider.GetRequiredService<IOptions<SignInOptions>>().Value;

        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().Contain("SignIn:ServerName is required.");
    }

    [Fact]
    public void AddSharedUi_BlankProviderName_FailsValidation()
    {
        using var provider = Build(new()
        {
            ["SignIn:ServerName"] = "srv",
            ["SignIn:IdentityProviders:0"] = "Contoso",
            ["SignIn:IdentityProviders:1"] = "",
        });

        var act = () => provider.GetRequiredService<IOptions<SignInOptions>>().Value;

        act.Should().Throw<OptionsValidationException>()
            .Which.Failures.Should().Contain("SignIn:IdentityProviders must contain non-empty display names.");
    }

    [Fact]
    public void AddSharedUi_StartupValidation_FailsForAnInvalidConfiguration()
    {
        using var provider = Build(new() { ["SignIn:ServerName"] = "" });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void AddSharedUi_StartupValidation_PassesForAValidConfiguration()
    {
        using var provider = Build(new() { ["SignIn:ServerName"] = "srv" });

        var act = () => provider.GetRequiredService<IStartupValidator>().Validate();

        act.Should().NotThrow();
    }

    [Fact]
    public void SignInProvider_DefaultsToEmptyStrings()
    {
        var provider = new SignInProvider();

        provider.Key.Should().BeEmpty();
        provider.Name.Should().BeEmpty();
    }

    [Fact]
    public void UiClasses_ExposeTheDesignSystemRecipes()
    {
        UiClasses.BrandButton.Should().Contain("bg-brand");
        UiClasses.Card.Should().Contain("rounded-xl");
        UiClasses.CardHeader.Should().Contain("border-b");
    }
}
