using Andor.Foundation.Infrastructure.Messaging;
using Andor.Goals.Application;
using Andor.Goals.Infrastructure;
using Andor.Goals.RestApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Goals.Binder;

public static class GoalsExtensions
{
    public const string ConnectionStringName = "Goals";

    public static WebApplicationBuilder UseGoals(this WebApplicationBuilder builder, IConfiguration configuration)
    {
        var services = builder.Services;
        _ = services.UseApi();

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();
        services.Configure<GoalCoverStorageOptions>(configuration.GetSection(GoalCoverStorageOptions.SectionName));
        if (!string.IsNullOrWhiteSpace(configuration[$"{GoalCoverStorageOptions.SectionName}:ConnectionString"]))
        {
            services.AddSingleton<IGoalCoverStorage, AzureBlobGoalCoverStorage>();
        }
        else
        {
            services.TryAddSingleton<IGoalCoverStorage, InMemoryGoalCoverStorage>();
        }

        services.AddScoped<IGoalRepository, GoalRepository>();
        services.AddScoped<IGoalsService, GoalsService>();
        services.AddScoped<IGoalsDataEraser, GoalsDataEraser>();

        services.Configure<GoalsAccountDeletedSubscriptionOptions>(
            configuration.GetSection(GoalsAccountDeletedSubscriptionOptions.SectionName));
        if (!string.IsNullOrWhiteSpace(configuration[$"{ServiceBusOptions.SectionName}:TopicName"])
            && (!string.IsNullOrWhiteSpace(configuration[$"{ServiceBusOptions.SectionName}:FullyQualifiedNamespace"])
                || !string.IsNullOrWhiteSpace(configuration[$"{ServiceBusOptions.SectionName}:ConnectionString"])))
        {
            services.WithAzureServiceBusMessaging(configuration);
        }
        services.AddHostedService<GoalsAccountDeletedConsumer>();

        services.AddHttpClient<IAccountsGateway, AccountsGateway>(client =>
            client.BaseAddress = NormalizeBaseAddress(configuration["Accounts:BaseUrl"], "https+http://accounts-api"));

        services.AddHttpClient<IAssetsGateway, AssetsGateway>(client =>
            client.BaseAddress = NormalizeBaseAddress(configuration["Assets:BaseUrl"], "https+http://assets-service"));

        services.AddDbContext<GoalsContext>(options =>
        {
            var connectionString = configuration.GetConnectionString(ConnectionStringName);
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                options.UseSqlServer(connectionString);
            }
        });

        return builder;
    }

    public static async Task ApplyGoalsMigrationsAsync(this WebApplication app)
    {
        if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString(ConnectionStringName)))
        {
            return;
        }

        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<GoalsContext>();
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
