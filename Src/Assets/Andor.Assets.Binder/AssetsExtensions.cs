using Andor.Assets.Application;
using Andor.Assets.Application.Import;
using Andor.Assets.Application.Tax;
using Andor.Assets.Infrastructure;
using Andor.Assets.RestApi;
using Andor.Foundation.Binder;
using Andor.Foundation.Infrastructure;
using Andor.Foundation.Infrastructure.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Assets.Binder;

public static class AssetsExtensions
{
    public const string ConnectionStringName = "Assets";

    public static WebApplicationBuilder UseAssets(this WebApplicationBuilder builder, IConfiguration configuration)
    {
        var services = builder.Services;
        _ = services.UseApi();

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();
        services.AddScoped<IAssetRepository, AssetRepository>();
        services.AddScoped<IAssetsService, AssetsService>();
        services.AddScoped<IBrokerRepository, BrokerRepository>();
        services.AddScoped<IBrokersService, BrokersService>();
        services.AddScoped<IHoldingRepository, HoldingRepository>();
        services.AddScoped<IHoldingsService, HoldingsService>();
        services.AddScoped<IBrokerImportRepository, BrokerImportRepository>();
        services.AddScoped<IBrokerImportService, BrokerImportService>();
        services.AddScoped<ISecurityRepository, SecurityRepository>();
        services.AddScoped<ITaxSummaryRepository, TaxSummaryRepository>();
        services.AddScoped<ITaxSummaryService, TaxSummaryService>();
        services.AddSingleton<ITaxWorkbookWriter, TaxWorkbookWriter>();
        services.AddSingleton<IBrokerTableReader, BrokerTableReader>();
        services.AddSingleton<IBrokerTemplateWriter, BrokerTemplateWriter>();
        services.AddScoped<IAssetsDataEraser, AssetsDataEraser>();

        services.Configure<AssetsAccountDeletedSubscriptionOptions>(
            configuration.GetSection(AssetsAccountDeletedSubscriptionOptions.SectionName));
        if (!string.IsNullOrWhiteSpace(configuration[$"{ServiceBusOptions.SectionName}:TopicName"])
            && (!string.IsNullOrWhiteSpace(configuration[$"{ServiceBusOptions.SectionName}:FullyQualifiedNamespace"])
                || !string.IsNullOrWhiteSpace(configuration[$"{ServiceBusOptions.SectionName}:ConnectionString"])))
        {
            services.WithAzureServiceBusMessaging(configuration);
        }
        services.AddHostedService<AssetsAccountDeletedConsumer>();

        services.Configure<AssetAttachmentStorageOptions>(configuration.GetSection(AssetAttachmentStorageOptions.SectionName));
        if (!string.IsNullOrWhiteSpace(configuration[$"{AssetAttachmentStorageOptions.SectionName}:ConnectionString"]))
        {
            services.AddSingleton<IAssetAttachmentStorage, AzureBlobAssetAttachmentStorage>();
        }
        else
        {
            services.AddSingleton<IAssetAttachmentStorage, InMemoryAssetAttachmentStorage>();
        }

        services.Configure<AssetAiOptions>(configuration.GetSection(AssetAiOptions.SectionName));
        services.AddSingleton<IAssetDocumentExtractor, AnthropicAssetDocumentExtractor>();
        services.AddSingleton<IBrokerFileAi, AnthropicBrokerFileAi>();

        services.AddHttpClient<IAccountsGateway, AccountsGateway>(client =>
            client.BaseAddress = NormalizeBaseAddress(configuration["Accounts:BaseUrl"], "https+http://accounts-api"));

        services.AddHttpClient<IAiAllowanceGateway, AiAllowanceGateway>(client =>
            client.BaseAddress = NormalizeBaseAddress(configuration["Accounts:BaseUrl"], "https+http://accounts-api"));

        services.AddDbContext<AssetsContext>(options =>
        {
            var connectionString = configuration.GetConnectionString(ConnectionStringName);
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                options.UseSqlServer(connectionString);
            }
        });

        return builder;
    }

    public static async Task ApplyAssetsMigrationsAsync(this WebApplication app)
    {
        if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString(ConnectionStringName)))
        {
            return;
        }

        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AssetsContext>();
        if (context.Database.IsRelational())
        {
            await context.Database.MigrateAsync();
        }
    }

    private static Uri NormalizeBaseAddress(string? configured, string fallback)
    {
        var raw = string.IsNullOrWhiteSpace(configured) ? fallback : configured.Trim();
        return new Uri(raw.EndsWith('/') ? raw : $"{raw}/");
    }
}
