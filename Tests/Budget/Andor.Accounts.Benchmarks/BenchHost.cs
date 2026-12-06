using Andor.Accounts.Application.Budgets;
using Andor.Accounts.Application.Dashboard;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Domain.AnnualBudgets.Repositories;
using Andor.Accounts.Domain.Members;
using Andor.Accounts.Domain.SubCategories.Repositories;
using Andor.Accounts.Infrastructure.Context;
using Andor.Accounts.Infrastructure.Realtime;
using Andor.Authorizations.Application;
using Andor.ComponentTests.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Accounts.Benchmarks;

/// <summary>
/// The real Accounts service (Program.cs, controllers, authorization policies, Akka, DI from the Binder) in a TestServer,
/// as the component tests run it, but on the LocalDB benchmark database instead of EF InMemory. Every service the dashboard
/// touches is wrapped in a <see cref="TimingProxy"/> and every command goes through <see cref="QueryTimingInterceptor"/>.
/// </summary>
internal sealed class BenchHost : ComponentTestWebApplicationFactory<Andor.Accounts.Service.UsersDirectory, AccountsContext>
{
    public static readonly QueryTimingInterceptor Interceptor = new();

    /// <summary>The services timed separately; nested calls show up as "outer &gt; inner".</summary>
    private static readonly Type[] Timed =
    [
        typeof(IDashboardService),
        typeof(IAccountQueriesRepository),
        typeof(IDashboardQueries),
        typeof(IHistoryWindowService),
        typeof(IBudgetVsActualService),
        typeof(IBudgetActualsQueries),
        typeof(ICommandsAnnualBudgetRepository),
        typeof(ICommandsSubCategoryRepository),
        typeof(IMemberPermissions),
        typeof(IMovementOutputBuilder),
        typeof(IMovementAttachmentsReader),
        typeof(IMemberProfileRepository),
        typeof(IAccountAccessResolver),
        typeof(IPermissionService),
        typeof(IEntitlementService),
    ];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        // The service's appsettings log at Information, which includes every EF command; written to the console here, that
        // would dominate the timings. Warnings only.
        _ = builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Warning",
            ["Logging:LogLevel:Microsoft.AspNetCore"] = "Warning",
            ["Logging:LogLevel:Microsoft.EntityFrameworkCore"] = "Warning",
        }));
    }

    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        // Replace the InMemory store the base factory registered with the LocalDB benchmark database (same interceptor as
        // production's WithAccountsDbContext, plus the timing one).
        services.RemoveAll<DbContextOptions<AccountsContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<AccountsContext>>();
        _ = services.AddDbContext<AccountsContext>((sp, options) => options
            .UseSqlServer(BenchDatabase.ConnectionString)
            .AddInterceptors(sp.GetRequiredService<AccountRealtimeInterceptor>(), Interceptor));

        foreach (var type in Timed)
        {
            services.Decorate(type);
        }
    }
}
