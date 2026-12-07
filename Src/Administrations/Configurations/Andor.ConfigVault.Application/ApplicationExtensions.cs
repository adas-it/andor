using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.ConfigVault.Application;

public static class ApplicationExtensions
{
    public static IServiceCollection WithConfigVaultApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IVaultManagementService, VaultManagementService>();
        services.AddScoped<IVaultBootstrapService, VaultBootstrapService>();
        services.AddScoped<IVaultProvisioningService, VaultProvisioningService>();
        services.AddScoped<IVaultOperatorService, VaultOperatorService>();
        services.AddScoped<VaultExpiryAlertService>();
        return services;
    }
}
