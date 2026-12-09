using Andor.Accounts.Binder.Application;
using Andor.Accounts.Binder.Infrastructure;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.RestApi;
using Andor.Foundation.Application;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Routing;
using Andor.Accounts.Application.Realtime;

namespace Andor.Accounts.Binder;

public static class AccountsExtensions
{
    public static WebApplicationBuilder UseAccounts(this WebApplicationBuilder builder, IConfiguration configuration)
    {
        Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Configure(configuration["Encryption:DataKey"]);
        _ = builder.Services.AddScoped<ITenantService, TenantService>();

        _ = builder.Services.UseApi()
            .WithAccountsApplication()
            .WithAccountsInfrastructure(configuration);

        builder.Services.UseAccountsRealtime(configuration);

        return builder;
    }

    /// <summary>
    /// Azure SignalR Service connection string (ConfigVault secret <c>accounts-signalr</c>). Empty = in-memory SignalR,
    /// fine for development and a single replica.
    /// </summary>
    public const string AzureSignalRKey = "Azure:SignalR:ConnectionString";

    /// <summary>
    /// A development machine uses Azure SignalR only when asked: a resource shared with a deployed environment hands
    /// that environment's connections (and their tokens) to the developer's server (#256).
    /// </summary>
    public static bool UsesAzureSignalR(IConfiguration configuration)
        => !string.IsNullOrWhiteSpace(configuration[AzureSignalRKey])
            && (!string.Equals(configuration["environment"] ?? configuration["ASPNETCORE_ENVIRONMENT"], "Development",
                    StringComparison.OrdinalIgnoreCase)
                || string.Equals(configuration["Azure:SignalR:UseInDevelopment"], "true", StringComparison.OrdinalIgnoreCase));

    /// <summary>The account hub and the notifier the save interceptor and the cash-flow projection push through.</summary>
    private static void UseAccountsRealtime(this IServiceCollection services, IConfiguration configuration)
    {
        services.Replace(ServiceDescriptor.Singleton<IAccountRealtimeNotifier, SignalRAccountRealtimeNotifier>());

        var signalR = services.AddSignalR(options => options.MaximumReceiveMessageSize = 16 * 1024);
        var azureSignalR = configuration[AzureSignalRKey];
        if (UsesAzureSignalR(configuration))
        {
            signalR.AddAzureSignalR(options => options.ConnectionString = azureSignalR);
        }
    }

    /// <summary>The hub at <c>/hubs/account</c> (<c>/accounts/hubs/account</c> through the gateway).</summary>
    public static IEndpointRouteBuilder MapAccountHub(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHub<AccountHub>(AccountHub.Path);
        return endpoints;
    }

    /// <summary>WebSocket/SSE clients cannot send headers: the hub's token comes as <c>access_token</c> in the query string.</summary>
    public static IApplicationBuilder UseAccountHubToken(this IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(AccountHub.Path) &&
                string.IsNullOrEmpty(context.Request.Headers.Authorization) &&
                AccountHub.BearerTokenOf(context.Request) is { Length: > 0 } token)
            {
                context.Request.Headers.Authorization = $"Bearer {token}";
            }

            await next(context);
        });

    public static Task ApplyAccountsMigrationsAsync(this WebApplication app)
        => app.Services.ApplyAccountsMigrationsAsync();

    /// <summary>
    /// Seeds the default currency ("BRL") used when an account is created without an explicit
    /// one (e.g. auto-created from the signup flow). Placeholder until currencies get a real
    /// admin surface.
    /// </summary>
    public static async Task SeedDefaultCurrencyAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();

        var repository = scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>();

        var existing = await repository.GetByIsoAsync("BRL", CancellationToken.None);

        if (existing != null)
        {
            return;
        }

        // Same id as the shared currency lookup and the SeedCurrencies migration.
        var brl = Andor.Shared.Lookups.Currency.GetByISO("BRL");
        var (result, currency) = Currency.New(new Name(brl.Name), brl.ISO, brl.Symbol, Andor.Accounts.Domain.Currencies.ValueObjects.CurrencyId.Load(brl.Id));

        if (result.IsSuccess && currency != null)
        {
            await repository.PersistAsync(currency, CancellationToken.None);
        }
    }
}
