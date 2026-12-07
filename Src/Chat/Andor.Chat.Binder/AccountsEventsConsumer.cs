using Andor.Chat.Application;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Andor.Chat.Binder;

public sealed class ChatAccountsSubscriptionOptions
{
    public const string SectionName = "AccountsEventsSubscription";

    public string TopicName { get; set; } = "andor-accounts-events";
    public string SubscriptionName { get; set; } = "chat-movement-changes";
}

/// <summary>
/// Accounts topic → system messages of the chat (subject <c>AccountMovementChangedByOtherDomainEvent</c>) and removal
/// of the chat of a deleted account. Other subjects are completed and ignored. Without a configured subscription the
/// consumer logs and stays idle.
/// </summary>
internal sealed class AccountsEventsConsumer(
    ServiceBusClient client,
    IOptions<ChatAccountsSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<AccountsEventsConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(options.Value.TopicName) || string.IsNullOrWhiteSpace(options.Value.SubscriptionName))
        {
            logger.LogWarning("AccountsEventsSubscription is not configured: the chat will not get system messages.");
            return;
        }

        await using var processor = client.CreateProcessor(options.Value.TopicName, options.Value.SubscriptionName);
        processor.ProcessMessageAsync += ProcessAsync;
        processor.ProcessErrorAsync += args =>
        {
            logger.LogError(args.Exception, "Accounts events consumer error ({Source}).", args.ErrorSource);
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
        if (args.Message.Subject == AccountDeletedMessage.Subject)
        {
            var deleted = args.Message.Body.ToObjectFromJson<AccountDeletedMessage>();
            using var scope = scopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IChatDataEraser>().EraseAsync(deleted!.Id, args.CancellationToken);
        }
        else if (args.Message.Subject == MovementChangedByOtherMessage.Subject)
        {
            var message = args.Message.Body.ToObjectFromJson<MovementChangedByOtherMessage>();
            using var scope = scopeFactory.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IMovementChangedHandler>().HandleAsync(message!, args.CancellationToken);
        }

        await args.CompleteMessageAsync(args.Message, args.CancellationToken);
    }
}
