using Andor.Foundation.Application;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.Service.Consumers;

public sealed class TrialEndingNoticeSubscriptionOptions
{
    public const string SectionName = "TrialEndingNoticeSubscription";

    public string TopicName { get; set; } = string.Empty;

    public string SubscriptionName { get; set; } = string.Empty;
}

/// <summary>
/// Consumes <c>SubscriptionTrialWillEnd</c> events from the Subscriptions topic and enqueues the
/// trial-ending notification in Communications' <c>RequestNotification</c> queue. Only that.
/// </summary>
public sealed class TrialEndingNoticeConsumer : BackgroundService
{
    private readonly ServiceBusProcessor _processor;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TrialEndingNoticeConsumer> _logger;

    public TrialEndingNoticeConsumer(
        ServiceBusClient client,
        IOptions<TrialEndingNoticeSubscriptionOptions> options,
        IServiceScopeFactory scopeFactory,
        ILogger<TrialEndingNoticeConsumer> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(options.Value.TopicName) || string.IsNullOrWhiteSpace(options.Value.SubscriptionName))
        {
            throw new InvalidOperationException(
                "TrialEndingNoticeSubscription:TopicName and SubscriptionName must be configured.");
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
        if (args.Message.Subject != "SubscriptionTrialWillEnd")
        {
            await args.CompleteMessageAsync(args.Message, args.CancellationToken);
            return;
        }

        using var scope = _scopeFactory.CreateScope();

        try
        {
            var trial = args.Message.Body.ToObjectFromJson<TrialWillEndMessage>()
                ?? throw new InvalidOperationException("The service bus message body is empty.");

            await scope.ServiceProvider.GetRequiredService<IMessageSenderInterface>().QueueSendAsync(
                "RequestNotification",
                TrialEndingNotice.For(trial),
                $"trial-ending-{args.Message.MessageId}",
                args.CancellationToken);

            await args.CompleteMessageAsync(args.Message, args.CancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not send trial-ending notice for {Subject}; it will be retried.", args.Message.Subject);
            await args.AbandonMessageAsync(args.Message, cancellationToken: args.CancellationToken);
        }
    }

    private Task ProcessErrorAsync(ProcessErrorEventArgs args)
    {
        _logger.LogError(args.Exception, "Error receiving Subscriptions trial-ending events.");
        return Task.CompletedTask;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await _processor.DisposeAsync();
    }
}
