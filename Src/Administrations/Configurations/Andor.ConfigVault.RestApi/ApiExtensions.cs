using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.ConfigVault.RestApi;

public static class ApiExtensions
{
    public static IServiceCollection UseConfigVaultApi(this IServiceCollection services)
    {
        services.AddControllers()
            .PartManager.ApplicationParts.Add(new AssemblyPart(typeof(VaultController).Assembly));

        return services;
    }
}
