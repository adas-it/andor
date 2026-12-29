using Akka.DependencyInjection;
using Akka.Hosting;
using Andor.Chat.Application;
using Andor.Chat.Infrastructure;
using Andor.Chat.RestApi;
using Andor.Foundation.Binder;
using Andor.Foundation.Infrastructure;
using Andor.Foundation.Infrastructure.Messaging;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Andor.Chat.Binder;

public static class ChatExtensions
{
    public const string ConnectionStringName = "Chat";

    /// <summary>
    /// Azure SignalR Service connection string (ConfigVault secret <c>chat-signalr</c>). Empty = in-memory SignalR,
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

    public static WebApplicationBuilder UseChat(this WebApplicationBuilder builder, IConfiguration configuration)
    {
        var services = builder.Services;
        _ = services.UseApi();

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IAkkaModule, ChatAkkaModule>();
        services.AddSingleton<ChatRateLimiter>();
        services.AddHttpContextAccessor();
        services.AddScoped<ChatCallerContext>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<IMovementChangedHandler, MovementChangedHandler>();
        services.AddScoped<IChatDataEraser, Andor.Chat.Infrastructure.ChatDataEraser>();
        services.AddScoped<IChatRepository, ChatRepository>();
        services.AddScoped<IChatRealtimeHandler, ChatRealtimeHandler>();
        services.AddScoped<IChatNotificationsHandler, ChatNotificationsHandler>();
        services.AddSingleton<IChatNotificationSender, ServiceBusChatNotificationSender>();
        services.AddSingleton<IChatNotifier, SignalRChatNotifier>();

        // Accounts through service discovery (Aspire: "https+http://accounts-api"); the caller's token goes along.
        services.AddHttpClient<IAccountsGateway, AccountsGateway>(client =>
            client.BaseAddress = new Uri(configuration["Accounts:BaseUrl"] ?? "https+http://accounts-api"));
        services.AddHttpClient(SubjectsGateway.AssetsClientName, client =>
            client.BaseAddress = new Uri(configuration["Assets:BaseUrl"] ?? "https+http://assets-api"));
        services.AddHttpClient(SubjectsGateway.GoalsClientName, client =>
            client.BaseAddress = new Uri(configuration["Goals:BaseUrl"] ?? "https+http://goals-api"));
        services.AddScoped<ISubjectsGateway, SubjectsGateway>();

        var signalR = services.AddSignalR(options => options.MaximumReceiveMessageSize = 64 * 1024);
        var azureSignalR = configuration[AzureSignalRKey];
        if (UsesAzureSignalR(configuration))
        {
            signalR.AddAzureSignalR(options =>
            {
                options.ConnectionString = azureSignalR;
                // Through Azure SignalR the hub sees the service's own access_token, not the user's JWT, and the hub
                // needs the JWT to ask Accounts for chat.view. The negotiate hits this server with the JWT: keep it
                // as a claim of the connection (ChatHub.UserTokenClaim).
                options.ClaimsProvider = context =>
                {
                    var token = ChatHub.BearerTokenOf(context.Request);
                    return string.IsNullOrWhiteSpace(token)
                        ? context.User.Claims
                        : context.User.Claims.Append(new System.Security.Claims.Claim(ChatHub.UserTokenClaim, token));
                };
            });
        }

        Andor.Foundation.Infrastructure.Encryption.FieldEncryption.Configure(configuration["Encryption:DataKey"]);
        services.AddDbContext<ChatContext>(options =>
        {
            // Component tests blank this key and use the EF Core InMemory provider instead.
            var connectionString = configuration.GetConnectionString(ConnectionStringName);
            if (!string.IsNullOrWhiteSpace(connectionString))
            {
                options.UseSqlServer(connectionString);
            }
        });

        services.WithAzureServiceBusMessaging(configuration);
        services.AddScoped<IOutboxContextProvider, ChatOutboxContextProvider>();
        services.AddOutboxDispatcher();
        services.Configure<ChatAccountsSubscriptionOptions>(configuration.GetSection(ChatAccountsSubscriptionOptions.SectionName));
        services.Configure<ChatAccountDeletedSubscriptionOptions>(configuration.GetSection(ChatAccountDeletedSubscriptionOptions.SectionName));
        services.Configure<ChatRealtimeSubscriptionOptions>(configuration.GetSection(ChatRealtimeSubscriptionOptions.SectionName));
        services.Configure<ChatNotificationsSubscriptionOptions>(configuration.GetSection(ChatNotificationsSubscriptionOptions.SectionName));
        services.AddHostedService<ChatMovementChangesConsumer>();
        services.AddHostedService<ChatAccountDeletedConsumer>();
        services.AddHostedService<ChatRealtimeConsumer>();
        services.AddHostedService<ChatNotificationsConsumer>();
        services.AddHostedService(sp => new Andor.Foundation.Infrastructure.Encryption.EncryptionBackfillJob<ChatContext>(
            sp.GetRequiredService<IServiceScopeFactory>(),
            [new("Chat", "Messages", "Text"), new("Chat", "Messages", "SystemPayload")],
            sp.GetRequiredService<ILogger<Andor.Foundation.Infrastructure.Encryption.EncryptionBackfillJob<ChatContext>>>()));

        return builder;
    }

    /// <summary>The hub at <c>/hubs/chat</c> (<c>/chat/hubs/chat</c> through the gateway).</summary>
    public static IEndpointRouteBuilder MapChatHub(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHub<ChatHub>(ChatHub.Path);
        return endpoints;
    }

    /// <summary>WebSocket/SSE clients cannot send headers: the hub's token comes as <c>access_token</c> in the query string.</summary>
    public static IApplicationBuilder UseChatHubToken(this IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(ChatHub.Path) &&
                string.IsNullOrEmpty(context.Request.Headers.Authorization) &&
                context.Request.Query["access_token"].ToString() is { Length: > 0 } token)
            {
                context.Request.Headers.Authorization = $"Bearer {token}";
            }

            await next(context);
        });

    public static async Task ApplyChatMigrationsAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<ChatContext>();
        if (context.Database.IsRelational())
        {
            await context.Database.MigrateAsync();
        }
        else
        {
            await context.Database.EnsureCreatedAsync();
        }

        var log = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Chat");
        log.LogInformation("Chat realtime: {Mode}.",
            UsesAzureSignalR(app.Configuration) ? "Azure SignalR Service" : "in-memory SignalR");
    }
}

internal sealed class ChatAkkaModule : IAkkaModule
{
    public void Configure(AkkaConfigurationBuilder builder, IServiceProvider provider)
        => builder.WithActors((system, registry) =>
        {
            var resolver = DependencyResolver.For(system);
            registry.Register<ChatManagerActor>(system.ActorOf(resolver.Props<ChatManagerActor>(), nameof(ChatManagerActor)));
        });
}

/// <summary>Lets the shared <see cref="OutboxDispatcher"/> drain the chat's Outbox (notices to Communications).</summary>
internal sealed class ChatOutboxContextProvider(IConfiguration configuration) : IOutboxContextProvider
{
    public IReadOnlyCollection<PrincipalContext> CreateContexts()
    {
        var optionsBuilder = new DbContextOptionsBuilder<ChatContext>();
        _ = optionsBuilder.UseSqlServer(configuration.GetConnectionString(ChatExtensions.ConnectionStringName));
        return [new ChatContext(optionsBuilder.Options)];
    }
}
