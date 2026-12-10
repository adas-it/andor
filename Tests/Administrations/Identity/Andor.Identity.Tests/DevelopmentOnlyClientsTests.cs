using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace Andor.Identity.Tests;

/// <summary>The secrets in this public repository only work in Development.</summary>
public class DevelopmentOnlyClientsTests
{
    private const string OnboardingSecretKey = "OpenIddictClients:OnboardingService:ClientSecret";
    private const string AdminWebSecretKey = "OpenIddictClients:AdminWeb:ClientSecret";

    [Fact]
    public async Task Production_removes_the_console_client_seeded_before_and_uses_the_configured_secrets()
    {
        var database = $"identity-tests-{Guid.NewGuid():N}";
        await using var development = new IdentityApiFactory { DatabaseName = database };
        Assert.NotNull(await FindClientAsync(development, "console"));

        await using var production = Production(database);

        Assert.Null(await FindClientAsync(production, "console"));
        await using var scope = production.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var onboarding = await manager.FindByClientIdAsync("onboarding-service");
        Assert.True(await manager.ValidateClientSecretAsync(onboarding!, "configured-onboarding-secret"));
    }

    [Theory]
    [InlineData(OnboardingSecretKey)]
    [InlineData(AdminWebSecretKey)]
    public async Task Production_does_not_start_without_a_client_secret(string missingKey)
    {
        await using var production = Production($"identity-tests-{Guid.NewGuid():N}");
        production.Settings[missingKey] = "";

        var error = Assert.ThrowsAny<Exception>(() => production.CreateClient());

        Assert.Contains(missingKey, error.ToString());
    }

    private static IdentityApiFactory Production(string database)
    {
        var factory = new IdentityApiFactory { DatabaseName = database, EnvironmentName = "Production" };
        factory.Settings[OnboardingSecretKey] = "configured-onboarding-secret";
        factory.Settings[AdminWebSecretKey] = "configured-admin-web-secret";
        return factory;
    }

    private static async Task<object?> FindClientAsync(IdentityApiFactory factory, string clientId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>().FindByClientIdAsync(clientId);
    }
}
