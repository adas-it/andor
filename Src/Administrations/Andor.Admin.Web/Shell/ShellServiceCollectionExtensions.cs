using Microsoft.Extensions.Options;

namespace Andor.Admin.Web.Shell;

public static class ShellServiceCollectionExtensions
{
    public static IServiceCollection AddShell(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ShellOptions>(configuration.GetSection(ShellOptions.SectionName));
        services.AddScoped<ShellState>();
        services.AddScoped<InMemoryPendingChanges>();
        services.AddScoped<IPendingChanges>(sp => sp.GetRequiredService<InMemoryPendingChanges>());
        services.AddScoped(sp => new ShellUser("Administrator", "AD", sp.GetRequiredService<IOptions<ShellOptions>>().Value.ServerAddress));
        return services;
    }
}