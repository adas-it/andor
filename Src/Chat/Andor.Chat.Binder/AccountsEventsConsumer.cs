using Andor.Chat.Application;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Andor.Chat.Binder;

public abstract class ChatSubscriptionOptions
{
    public string TopicName { get; set; } = string.Empty;
    public string SubscriptionName { get; set; } = string.Empty;
}

public sealed class ChatAccountsSubscriptionOptions : ChatSubscriptionOptions
{
    public const string SectionName = "AccountsEventsSubscription";

    public ChatAccountsSubscriptionOptions()
    {
        TopicName = "andor-accounts-events";
        SubscriptionName = "chat-movement-changes";
    }
}

public sealed class ChatAccountDeletedSubscriptionOptions : ChatSubscriptionOptions
{
    public const string SectionName = "AccountDeletedSubscription";

    public ChatAccountDeletedSubscriptionOptions()
    {
        TopicName = "andor-accounts-events";
        SubscriptionName = "chat-account-deleted";
    }
}

public sealed class ChatRealtimeSubscriptionOptions : ChatSubscriptionOptions
{
    public const string SectionName = "ChatRealtimeSubscription";

    public ChatRealtimeSubscriptionOptions()
    {
        TopicName = "andor-chat-events";
        SubscriptionName = "chat-realtime";
    }
}

public sealed class ChatNotificationsSubscriptionOptions : ChatSubscriptionOptions
{
    public const string SectionName = "ChatNotificationsSubscription";

    public ChatNotificationsSubscriptionOptions()
    {
        TopicName = "andor-chat-events";
        SubscriptionName = "chat-notifications";
    }
}

internal abstract class ChatTopicConsumerBase<TOptions>(
    ServiceBusClient client,
    IOptions<TOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger logger,
    string sectionName) : BackgroundService
    where TOptions : ChatSubscriptionOptions
{
    protected IServiceScopeFactory ScopeFactory => scopeFactory;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(options.Value.TopicName) || string.IsNullOrWhiteSpace(options.Value.SubscriptionName))
        {
            logger.LogWarning("{Section} is not configured: consumer will stay idle.", sectionName);
            return;
        }

        await using var processor = client.CreateProcessor(options.Value.TopicName, options.Value.SubscriptionName);
        processor.ProcessMessageAsync += ProcessAsync;
        processor.ProcessErrorAsync += args =>
        {
            logger.LogError(args.Exception, "{Section} consumer error ({Source}).", sectionName, args.ErrorSource);
            return Task.CompletedTask;
        };

        await processor.StartProcessingAsync(stoppingToken);
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown: the stopping token was cancelled.
        }
        finally
        {
            await processor.StopProcessingAsync(CancellationToken.None);
        }
    }

    private async Task ProcessAsync(ProcessMessageEventArgs args)
    {
        await HandleMessageAsync(args);
        await args.CompleteMessageAsync(args.Message, args.CancellationToken);
    }

    protected abstract Task HandleMessageAsync(ProcessMessageEventArgs args);
}

/// <summary>
/// Single-responsibility consumer: Accounts topic → system messages of the chat (movement edited, deleted, or reverted).
/// </summary>
internal sealed class ChatMovementChangesConsumer(
    ServiceBusClient client,
    IOptions<ChatAccountsSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<ChatMovementChangesConsumer> logger)
    : ChatTopicConsumerBase<ChatAccountsSubscriptionOptions>(client, options, scopeFactory, logger, ChatAccountsSubscriptionOptions.SectionName)
{
    protected override async Task HandleMessageAsync(ProcessMessageEventArgs args)
    {
        if (MovementEventReader.Reads(args.Message.Subject) &&
            MovementEventReader.Read(args.Message.Body.ToString()) is { } message)
        {
            using var scope = ScopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IMovementChangedHandler>().HandleAsync(message, args.CancellationToken);
        }
    }
}

/// <summary>
/// Single-responsibility consumer: Accounts topic → erases chat data of a deleted account.
/// </summary>
internal sealed class ChatAccountDeletedConsumer(
    ServiceBusClient client,
    IOptions<ChatAccountDeletedSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<ChatAccountDeletedConsumer> logger)
    : ChatTopicConsumerBase<ChatAccountDeletedSubscriptionOptions>(client, options, scopeFactory, logger, ChatAccountDeletedSubscriptionOptions.SectionName)
{
    protected override async Task HandleMessageAsync(ProcessMessageEventArgs args)
    {
        if (args.Message.Subject == AccountDeletedMessage.Subject)
        {
            var deleted = args.Message.Body.ToObjectFromJson<AccountDeletedMessage>();
            if (deleted is not null)
            {
                using var scope = ScopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IChatDataEraser>().EraseAsync(deleted.Id, args.CancellationToken);
            }
        }
    }
}

/// <summary>
/// Single-responsibility consumer: Chat topic → real-time SignalR pushes.
/// </summary>
internal sealed class ChatRealtimeConsumer(
    ServiceBusClient client,
    IOptions<ChatRealtimeSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<ChatRealtimeConsumer> logger)
    : ChatTopicConsumerBase<ChatRealtimeSubscriptionOptions>(client, options, scopeFactory, logger, ChatRealtimeSubscriptionOptions.SectionName)
{
    protected override async Task HandleMessageAsync(ProcessMessageEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(args.Message.Subject))
        {
            return;
        }

        using var scope = ScopeFactory.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IChatRealtimeHandler>()
            .HandleAsync(args.Message.Subject, args.Message.Body.ToString(), args.CancellationToken);
    }
}

/// <summary>
/// Single-responsibility consumer: Chat topic → Communications notifications (topic opened, reply, mention).
/// </summary>
internal sealed class ChatNotificationsConsumer(
    ServiceBusClient client,
    IOptions<ChatNotificationsSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<ChatNotificationsConsumer> logger)
    : ChatTopicConsumerBase<ChatNotificationsSubscriptionOptions>(client, options, scopeFactory, logger, ChatNotificationsSubscriptionOptions.SectionName)
{
    protected override async Task HandleMessageAsync(ProcessMessageEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(args.Message.Subject))
        {
            return;
        }

        using var scope = ScopeFactory.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IChatNotificationsHandler>()
            .HandleAsync(args.Message.Subject, args.Message.Body.ToString(), args.CancellationToken);
    }
}
