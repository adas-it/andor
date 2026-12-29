using Andor.Foundation.Infrastructure.Messaging;
using Andor.Tasks.Application;
using Andor.Tasks.Infrastructure;
using Andor.Tasks.RestApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Andor.Tasks.Binder;

public static class TasksExtensions
{
    public const string ConnectionStringName = "Tasks";

    public static WebApplicationBuilder UseTasks(this WebApplicationBuilder builder, IConfiguration configuration)
    {
        var services = builder.Services;
        _ = services.UseApi();

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpContextAccessor();
        services.AddScoped<ITaskRepository, TaskRepository>();
        services.AddScoped<ITasksService, TasksService>();
        services.AddScoped<ITasksDataEraser, TasksDataEraser>();

        services.Configure<TasksAccountDeletedSubscriptionOptions>(
            configuration.GetSection(TasksAccountDeletedSubscriptionOptions.SectionName));
        if (!string.IsNullOrWhiteSpace(configuration[$"{ServiceBusOptions.SectionName}:TopicName"])
            && (!string.IsNullOrWhiteSpace(configuration[$"{ServiceBusOptions.SectionName}:FullyQualifiedNamespace"])
                || !string.IsNullOrWhiteSpace(configuration[$"{ServiceBusOptions.SectionName}:ConnectionString"])))
        {
            services.WithAzureServiceBusMessaging(configuration);
            services.AddScoped<ITaskReminderSender, ServiceBusTaskReminderSender>();
            services.AddScoped<ITaskRemindersRunner, TaskRemindersRunner>();
            services.AddHostedService<TaskRemindersJob>();
        }
        services.AddHostedService<TasksAccountDeletedConsumer>();

        services.AddHttpClient<IAccountsGateway, AccountsGateway>(client =>
            client.BaseAddress = NormalizeBaseAddress(configuration["Accounts:BaseUrl"], "https+http://accounts-api"));
        services.AddHttpClient<IAssetsGateway, AssetsGateway>(client =>
            client.BaseAddress = NormalizeBaseAddress(configuration["Assets:BaseUrl"], "https+http://assets-api"));

        services.AddDbContext<TasksContext>(options =>
        {
            var connectionString = configuration.GetConnectionString(ConnectionStringName);
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                options.UseSqlServer(connectionString);
            }
        });

        return builder;
    }

    public static async Task ApplyTasksMigrationsAsync(this WebApplication app)
    {
        if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString(ConnectionStringName)))
        {
            return;
        }

        using var scope = app.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TasksContext>();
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
