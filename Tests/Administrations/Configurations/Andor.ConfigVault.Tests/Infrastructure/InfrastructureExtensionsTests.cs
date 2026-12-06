using Andor.ConfigVault.Application;
using Andor.ConfigVault.Infrastructure;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Andor.ConfigVault.Tests.Infrastructure;

public class InfrastructureExtensionsTests
{
    private static ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.WithConfigVaultInfrastructure("Server=test-server;Database=test-vault");
        // Same registrations, but on an in-memory store so nothing connects to a database.
        services.RemoveAll<DbContextOptions<VaultContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<VaultContext>>();
        services.AddDbContext<VaultContext>(options => options.UseInMemoryDatabase($"vault-extensions-{Guid.NewGuid():N}"));
        return services.BuildServiceProvider();
    }

    [Fact]
    public void WithConfigVaultInfrastructure_ShouldRegisterPersistenceAndCrypto()
    {
        using var provider = Provider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IVaultRepository>().Should().BeOfType<VaultRepository>();
        provider.GetRequiredService<IVaultTokenCodec>().Should().BeOfType<VaultTokenCodec>();
        provider.GetRequiredService<IVaultSecretProtector>().Should().BeOfType<VaultSecretProtector>();
    }

    [Fact]
    public void WithConfigVaultInfrastructure_ShouldExposeTheVaultDatabaseToTheOutboxDispatcher()
    {
        using var provider = Provider();
        using var scope = provider.CreateScope();

        var contexts = scope.ServiceProvider.GetRequiredService<IOutboxContextProvider>().CreateContexts();

        try
        {
            contexts.Should().ContainSingle().Which.Should().BeOfType<VaultContext>();
        }
        finally
        {
            foreach (var context in contexts)
                context.Dispose();
        }
    }

    [Fact]
    public async Task HealthCheck_ShouldBeHealthyWhenTheVaultDatabaseIsReachable()
    {
        using var provider = Provider();
        using var scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<HealthCheckServiceOptions>>().Value
            .Registrations.Single(r => r.Name == "configvault-database");

        var check = service.Factory(scope.ServiceProvider);
        var report = await check.CheckHealthAsync(new HealthCheckContext { Registration = service }, TestContext.Current.CancellationToken);

        report.Status.Should().Be(HealthStatus.Healthy);
    }
}
