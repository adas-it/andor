using Andor.Accounts.Application.History;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.Service.Consumers;

public abstract class TopicSubscriptionOptions
{
    public string TopicName { get; set; } = string.Empty;
    public string SubscriptionName { get; set; } = string.Empty;
}

public sealed class MovementHistorySubscriptionOptions : TopicSubscriptionOptions
{
    public const string SectionName = "MovementHistorySubscription";
}

public sealed class AccountHistorySubscriptionOptions : TopicSubscriptionOptions
{
    public const string SectionName = "AccountHistorySubscription";
}

public sealed class MovementNoticesSubscriptionOptions : TopicSubscriptionOptions
{
    public const string SectionName = "MovementNoticesSubscription";
}

public sealed class CardInvoicesSubscriptionOptions : TopicSubscriptionOptions
{
    public const string SectionName = "CardInvoicesSubscription";
}

public sealed class AccountRealtimeSubscriptionOptions : TopicSubscriptionOptions
{
    public const string SectionName = "AccountRealtimeSubscription";
}

public sealed class AutoRealizedNoticesSubscriptionOptions : TopicSubscriptionOptions
{
    public const string SectionName = "AutoRealizedNoticesSubscription";
}

public sealed class ImportedRecurrencesSubscriptionOptions : TopicSubscriptionOptions
{
    public const string SectionName = "ImportedRecurrencesSubscription";
}

public sealed class ReceiptRealizerSubscriptionOptions : TopicSubscriptionOptions
{
    public const string SectionName = "ReceiptRealizerSubscription";
}

public sealed class UpgradeRequestNoticesSubscriptionOptions : TopicSubscriptionOptions
{
    public const string SectionName = "UpgradeRequestNoticesSubscription";
}

/// <summary>
/// A subscription of the "andor-accounts-events" topic with a single job, done by <typeparamref name="THandler"/> in a
/// fresh scope per message. A failure leaves the message for a retry.
/// </summary>
public abstract class AccountEventConsumer<THandler> : BackgroundService
    where THandler : IAccountEventHandler
{
    private readonly ServiceBusProcessor _processor;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger _logger;

    protected AccountEventConsumer(ServiceBusClient client, TopicSubscriptionOptions options, IServiceScopeFactory scopeFactory,
        ILogger logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(options.TopicName) || string.IsNullOrWhiteSpace(options.SubscriptionName))
        {
            throw new InvalidOperationException($"TopicName and SubscriptionName of {typeof(THandler).Name} must be configured.");
        }

        _processor = client.CreateProcessor(options.TopicName, options.SubscriptionName);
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

    protected virtual async Task ProcessMessageAsync(ProcessMessageEventArgs args)
    {
        using var scope = _scopeFactory.CreateScope();
        await scope.ServiceProvider.GetRequiredService<THandler>()
            .HandleAsync(args.Message.Subject, args.Message.Body.ToString(), args.CancellationToken);
        await args.CompleteMessageAsync(args.Message, args.CancellationToken);
    }

    private Task ProcessErrorAsync(ProcessErrorEventArgs args)
    {
        _logger.LogError(args.Exception, "Error processing a message of {Handler}.", typeof(THandler).Name);
        return Task.CompletedTask;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // The processor is stopped by ExecuteAsync before it is disposed (see CashFlowProjectionConsumer).
        await base.StopAsync(cancellationToken);
        await _processor.DisposeAsync();
    }
}

public sealed class MovementHistoryConsumer(ServiceBusClient client, IOptions<MovementHistorySubscriptionOptions> options,
    IServiceScopeFactory scopeFactory, ILogger<MovementHistoryConsumer> logger)
    : AccountEventConsumer<MovementHistoryWriter>(client, options.Value, scopeFactory, logger);

public sealed class AccountHistoryConsumer(ServiceBusClient client, IOptions<AccountHistorySubscriptionOptions> options,
    IServiceScopeFactory scopeFactory, ILogger<AccountHistoryConsumer> logger)
    : AccountEventConsumer<AccountHistoryWriter>(client, options.Value, scopeFactory, logger);

public sealed class MovementNoticesConsumer(ServiceBusClient client, IOptions<MovementNoticesSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory, ILogger<MovementNoticesConsumer> logger)
    : AccountEventConsumer<MovementNoticesSender>(client, options.Value, scopeFactory, logger);

public sealed class CardInvoicesConsumer(ServiceBusClient client, IOptions<CardInvoicesSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory, ILogger<CardInvoicesConsumer> logger)
    : AccountEventConsumer<Andor.Accounts.Application.Movements.CardInvoicesReassigner>(client, options.Value, scopeFactory, logger);

public sealed class AccountRealtimeConsumer(ServiceBusClient client, IOptions<AccountRealtimeSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory, ILogger<AccountRealtimeConsumer> logger)
    : AccountEventConsumer<Andor.Accounts.Application.Realtime.AccountRealtimeHandler>(client, options.Value, scopeFactory, logger);

public sealed class AutoRealizedMovementNoticesConsumer(ServiceBusClient client, IOptions<AutoRealizedNoticesSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory, ILogger<AutoRealizedMovementNoticesConsumer> logger)
    : AccountEventConsumer<Andor.Accounts.Application.Movements.AutoRealizedMovementNoticesHandler>(client, options.Value, scopeFactory, logger);

public sealed class ImportedRecurrencesConsumer(ServiceBusClient client, IOptions<ImportedRecurrencesSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory, ILogger<ImportedRecurrencesConsumer> logger)
    : AccountEventConsumer<Andor.Accounts.Application.Movements.ImportedRecurrencesHandler>(client, options.Value, scopeFactory, logger);

public sealed class ReceiptAttachmentRealizerConsumer(ServiceBusClient client, IOptions<ReceiptRealizerSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory, ILogger<ReceiptAttachmentRealizerConsumer> logger)
    : AccountEventConsumer<Andor.Accounts.Application.Movements.ReceiptAttachmentRealizer>(client, options.Value, scopeFactory, logger);

public sealed class UpgradeRequestNoticesConsumer(ServiceBusClient client, IOptions<UpgradeRequestNoticesSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory, ILogger<UpgradeRequestNoticesConsumer> logger)
    : AccountEventConsumer<UpgradeRequestNoticesHandler>(client, options.Value, scopeFactory, logger);
