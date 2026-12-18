using System.Text.Json;
using Andor.Accounts.Application.History;
using Andor.Foundation.Application;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.Service.Consumers;

public sealed class TrialEndingNoticeSubscriptionOptions : TopicSubscriptionOptions
{
    public const string SectionName = "TrialEndingNoticeSubscription";
}

/// <summary>
/// Handles <c>SubscriptionTrialWillEnd</c> events from the Subscriptions topic and enqueues the
/// trial-ending notification in Communications' <c>RequestNotification</c> queue. Only that.
/// </summary>
public sealed class TrialEndingNoticeHandler(IMessageSenderInterface sender) : IAccountEventHandler
{
    public async Task HandleAsync(string subject, string body, CancellationToken cancellationToken)
    {
        if (subject != "SubscriptionTrialWillEnd")
        {
            return;
        }

        var trial = JsonSerializer.Deserialize<TrialWillEndMessage>(body)
            ?? throw new InvalidOperationException("The service bus message body is empty.");

        await sender.QueueSendAsync(
            "RequestNotification",
            TrialEndingNotice.For(trial),
            $"trial-ending-{trial.BillingOwnerId:N}-{trial.TrialEndsAt:yyyyMMdd}",
            cancellationToken);
    }
}

/// <summary>
/// Consumes <c>SubscriptionTrialWillEnd</c> events from the Subscriptions topic via <see cref="TrialEndingNoticeHandler"/>.
/// </summary>
public sealed class TrialEndingNoticeConsumer(
    ServiceBusClient client,
    IOptions<TrialEndingNoticeSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<TrialEndingNoticeConsumer> logger)
    : AccountEventConsumer<TrialEndingNoticeHandler>(client, options.Value, scopeFactory, logger)
{
    protected override async Task ProcessMessageAsync(ProcessMessageEventArgs args)
    {
        try
        {
            await base.ProcessMessageAsync(args);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not send trial-ending notice for {Subject}; it will be retried.", args.Message.Subject);
            await args.AbandonMessageAsync(args.Message, cancellationToken: args.CancellationToken);
        }
    }
}
