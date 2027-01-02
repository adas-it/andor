using Akka.DependencyInjection;
using Akka.Hosting;
using Andor.Foundation.Binder;
using Andor.Foundation.Infrastructure;
using Andor.Foundation.Infrastructure.Messaging;
using Andor.Foundation.Infrastructure.Outbox;
using Andor.Subscriptions.Application.Actors;
using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Application.Services;
using Andor.Subscriptions.Domain.Repositories;
using Andor.Subscriptions.Infrastructure;
using Andor.Subscriptions.Infrastructure.Billing;
using Andor.Subscriptions.Infrastructure.Context;
using Andor.Subscriptions.RestApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Subscriptions.Binder;

public static class SubscriptionsExtensions
{
    public const string ConnectionStringName = "Subscriptions";

    public static WebApplicationBuilder UseSubscriptions(this WebApplicationBuilder builder, IConfiguration configuration)
    {
        var services = builder.Services;
        _ = services.UseApi();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IAkkaModule, SubscriptionsAkkaModule>();
        services.AddScoped<IPlanCatalogService, PlanCatalogService>();
        services.AddScoped<ISubscriptionService, SubscriptionService>();
        services.AddScoped<IBillingService, BillingService>();

        // Stripe: without stripe-api-key / stripe-webhook-secret in ConfigVault the service still runs, billing
        // endpoints answer "not configured" and plans cannot be linked to Stripe prices.
        services.Configure<StripeOptions>(configuration.GetSection(StripeOptions.SectionName));
        services.PostConfigure<StripeOptions>(options => options.PublicUrl = configuration["App:PublicUrl"] ?? options.PublicUrl);
        services.TryAddSingleton<IPaymentProvider, StripePaymentProvider>();
        services.AddScoped<IBillingStore, BillingStore>();

        // App Store and Google Play: without their keys in ConfigVault the app gets no products to sell.
        services.Configure<AppleStoreOptions>(configuration.GetSection(AppleStoreOptions.SectionName));
        services.Configure<GoogleStoreOptions>(configuration.GetSection(GoogleStoreOptions.SectionName));
        services.AddHttpClient(AppleAppStore.HttpClientName);
        services.AddHttpClient(GooglePlayStore.HttpClientName);
        services.AddSingleton<IAppStore, AppleAppStore>();
        services.AddSingleton<IAppStore, GooglePlayStore>();
        services.AddScoped<IStoreBillingService, StoreBillingService>();

        services.AddDbContext<SubscriptionsContext>(options =>
        {
            // Component tests blank this key and use the EF Core InMemory provider instead.
            var connectionString = configuration.GetConnectionString(ConnectionStringName);
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                options.UseSqlServer(connectionString);
            }
        });

        services.WithAzureServiceBusMessaging(configuration);
        services.AddMemoryCache();
        services.AddScoped<IPlanCatalogRepository, PlanCatalogRepository>();
        services.AddScoped<ISubscriptionRepository, SubscriptionRepository>();
        services.AddScoped<IOutboxContextProvider, SubscriptionsOutboxContextProvider>();
        services.AddOutboxDispatcher();

        return builder;
    }

    /// <summary>Migrates (and seeds the initial plans) on a relational database; creates the in-memory test store otherwise.</summary>
    public static async Task ApplySubscriptionsMigrationsAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<SubscriptionsContext>();

        if (context.Database.IsRelational())
        {
            await context.Database.MigrateAsync();
        }
        else
        {
            await context.Database.EnsureCreatedAsync();
        }

        // Every start publishes the current plans through the Outbox, so modules that keep a copy catch up even if they
        // started after the last change or missed it.
        var catalogs = scope.ServiceProvider.GetRequiredService<IPlanCatalogRepository>();
        if (await catalogs.GetForUpdateAsync(CancellationToken.None) is { } catalog)
        {
            catalog.PublishSnapshot();
            await catalogs.PersistAsync(catalog, CancellationToken.None);
        }
    }
}

internal sealed class SubscriptionsAkkaModule : IAkkaModule
{
    public void Configure(AkkaConfigurationBuilder builder, IServiceProvider provider)
    {
        builder.WithActors((system, registry) =>
        {
            var resolver = DependencyResolver.For(system);
            registry.Register<PlanCatalogManagerActor>(
                system.ActorOf(resolver.Props<PlanCatalogManagerActor>(), nameof(PlanCatalogManagerActor)));
            registry.Register<SubscriptionManagerActor>(
                system.ActorOf(resolver.Props<SubscriptionManagerActor>(), nameof(SubscriptionManagerActor)));
        });
    }
}

/// <summary>Lets the shared <see cref="OutboxDispatcher"/> drain this module's Outbox table.</summary>
internal sealed class SubscriptionsOutboxContextProvider(IConfiguration configuration) : IOutboxContextProvider
{
    public IReadOnlyCollection<PrincipalContext> CreateContexts()
    {
        var optionsBuilder = new DbContextOptionsBuilder<SubscriptionsContext>();
        _ = optionsBuilder.UseSqlServer(configuration.GetConnectionString(SubscriptionsExtensions.ConnectionStringName));
        return [new SubscriptionsContext(optionsBuilder.Options)];
    }
}
