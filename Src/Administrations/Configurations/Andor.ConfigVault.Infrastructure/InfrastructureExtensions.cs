using Andor.ConfigVault.Application;
using Andor.Foundation.Infrastructure;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Andor.ConfigVault.Infrastructure;

public static class InfrastructureExtensions
{
    /// <summary>Registers persistence, crypto and the Outbox source. Data Protection is configured by the Binder.</summary>
    public static IServiceCollection WithConfigVaultInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<VaultContext>(options => VaultContext.Configure(options, connectionString));
        services.AddScoped<IVaultRepository, VaultRepository>();
        services.AddSingleton<IVaultExpiryNotifier, VaultExpiryNotifier>();
        services.AddSingleton<IVaultTokenCodec, VaultTokenCodec>();
        services.AddSingleton<IVaultSecretProtector, VaultSecretProtector>();
        services.AddScoped<IOutboxContextProvider, VaultOutboxContextProvider>();
        services.AddHealthChecks().AddCheck<VaultDatabaseHealthCheck>("configvault-database");
        return services;
    }

    public static async Task MigrateConfigVaultAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<VaultContext>().Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Exposes the vault database to the shared OutboxDispatcher, which publishes the audit events.</summary>
internal sealed class VaultOutboxContextProvider(DbContextOptions<VaultContext> options) : IOutboxContextProvider
{
    public IReadOnlyCollection<PrincipalContext> CreateContexts() => [new VaultContext(options)];
}

internal sealed class VaultDatabaseHealthCheck(VaultContext vault) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        => await vault.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The vault database is unavailable.");
}
