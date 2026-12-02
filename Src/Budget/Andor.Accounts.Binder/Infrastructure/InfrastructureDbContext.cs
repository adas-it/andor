using Andor.Accounts.Application.Realtime;
using Andor.Accounts.Infrastructure.Context;
using Andor.Accounts.Infrastructure.Realtime;
using Andor.Foundation.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Accounts.Binder.Infrastructure;

internal static class InfrastructureDbContext
{
    internal static IServiceCollection WithAccountsDbContext(this IServiceCollection services,
        IConfiguration configuration)
    {
        // Pushes "what changed" to the account's clients right after each save (AccountHub).
        services.TryAddScoped<IAccountRealtimeNotifier, NoAccountRealtimeNotifier>();
        services.AddScoped<AccountRealtimeInterceptor>();
        return services.WithTenantDbContext<AccountsContext>((serviceProvider, options) =>
            options.AddInterceptors(serviceProvider.GetRequiredService<AccountRealtimeInterceptor>()));
    }

    internal static async Task ApplyAccountsMigrationsAsync(this IServiceProvider serviceProvider)
    {
        await serviceProvider.ApplyTenantMigrationsAsync<AccountsContext>(options => new AccountsContext(options));

        // Without SQL Server (component tests use EF InMemory) there are no migrations: create the store so model seed
        // data (the initial role permission matrix, ADR-0010) exists as it does after the migrations.
        await using var scope = serviceProvider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetService<AccountsContext>();
        if (context is not null && !context.Database.IsRelational())
        {
            await context.Database.EnsureCreatedAsync();
        }
    }
}
