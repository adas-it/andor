using Andor.Accounts.Application.Entitlements;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

using Andor.Foundation.Application;

namespace Andor.Accounts.Service.Consumers;

// Consumer-owned shapes of the Subscriptions events (ADR-0006): only the fields this module reads.
internal sealed record PlanSnapshotMessage(
    string Code,
    string Name,
    bool IsDefault,
    Dictionary<string, bool>? Features,
    Dictionary<string, long?>? Limits);

internal sealed record PlanCatalogChangedMessage(int Version, List<PlanSnapshotMessage>? Plans);

internal sealed record SubscriptionChangedMessage(
    Guid BillingOwnerId,
    string PlanCode,
    string Status,
    DateTime? CurrentPeriodEnd,
    DateTime EventDate);

public sealed class EntitlementsSyncSubscriptionOptions
{
    public const string SectionName = "EntitlementsSyncSubscription";

    public string TopicName { get; set; } = string.Empty;

    public string SubscriptionName { get; set; } = string.Empty;
}

/// <summary>
/// Keeps this module's copy of plans and subscriptions (ADR-0010) from the Subscriptions topic. Events are applied
/// idempotently (catalog version, event date), so redeliveries and the snapshot Subscriptions publishes at every start
/// are harmless. Failures are abandoned for a retry instead of being lost.
/// </summary>
public sealed class EntitlementsSyncConsumer : BackgroundService
{
    private readonly ServiceBusProcessor _processor;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<EntitlementsSyncConsumer> _logger;

    public EntitlementsSyncConsumer(
        ServiceBusClient client,
        IOptions<EntitlementsSyncSubscriptionOptions> options,
        IServiceScopeFactory scopeFactory,
        ILogger<EntitlementsSyncConsumer> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(options.Value.TopicName) || string.IsNullOrWhiteSpace(options.Value.SubscriptionName))
        {
            throw new InvalidOperationException(
                "EntitlementsSyncSubscription:TopicName and SubscriptionName must be configured.");
        }

        _processor = client.CreateProcessor(options.Value.TopicName, options.Value.SubscriptionName);
        _processor.ProcessMessageAsync += ProcessMessageAsync;
        _processor.ProcessErrorAsync += ProcessErrorAsync;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _processor.StartProcessingAsync(stoppingToken);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown: the delay only keeps the service alive until the host cancels it.
        }
        finally
        {
            await _processor.StopProcessingAsync(CancellationToken.None);
        }
    }

    private async Task ProcessMessageAsync(ProcessMessageEventArgs args)
    {
        using var scope = _scopeFactory.CreateScope();
        var projection = scope.ServiceProvider.GetRequiredService<IEntitlementsProjection>();

        try
        {
            switch (args.Message.Subject)
            {
                case "PlanCatalogChanged":
                    var catalog = args.Message.Body.ToObjectFromJson<PlanCatalogChangedMessage>()
            ?? throw new InvalidOperationException("The service bus message body is empty.");
                    await projection.ApplyPlanCatalogAsync(catalog.Version,
                        (catalog.Plans ?? []).Select(p => new PlanSnapshotInput(p.Code, p.Name, p.IsDefault,
                            p.Features ?? [], p.Limits ?? [])).ToList(),
                        args.CancellationToken);
                    break;

                case "SubscriptionChanged":
                    var subscription = args.Message.Body.ToObjectFromJson<SubscriptionChangedMessage>()
            ?? throw new InvalidOperationException("The service bus message body is empty.");
                    await projection.ApplySubscriptionAsync(subscription.BillingOwnerId, subscription.PlanCode,
                        subscription.Status, subscription.CurrentPeriodEnd, subscription.EventDate, args.CancellationToken);
                    break;

                case "SubscriptionTrialWillEnd":
                    var trial = args.Message.Body.ToObjectFromJson<TrialWillEndMessage>()
                        ?? throw new InvalidOperationException("The service bus message body is empty.");
                    await scope.ServiceProvider.GetRequiredService<IMessageSenderInterface>().QueueSendAsync(
                        "RequestNotification", TrialEndingNotice.For(trial), $"trial-ending-{args.Message.MessageId}",
                        args.CancellationToken);
                    break;
            }

            await args.CompleteMessageAsync(args.Message, args.CancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not apply {Subject} from Subscriptions; it will be retried.", args.Message.Subject);
            await args.AbandonMessageAsync(args.Message, cancellationToken: args.CancellationToken);
        }
    }

    private Task ProcessErrorAsync(ProcessErrorEventArgs args)
    {
        _logger.LogError(args.Exception, "Error receiving Subscriptions events.");
        return Task.CompletedTask;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // Stop the pump (ExecuteAsync's finally) before disposing it; see AccountCreatedConsumer.
        await base.StopAsync(cancellationToken);
        await _processor.DisposeAsync();
    }
}
