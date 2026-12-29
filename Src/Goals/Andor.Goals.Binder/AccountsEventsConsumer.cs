using Andor.Goals.Application;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Andor.Goals.Binder;

public sealed class GoalsAccountDeletedSubscriptionOptions
{
    public const string SectionName = "AccountDeletedSubscription";

    public string TopicName { get; set; } = "andor-accounts-events";
    public string SubscriptionName { get; set; } = "goals-account-deleted";
}

internal sealed class GoalsAccountDeletedConsumer(
    IServiceProvider serviceProvider,
    IOptions<GoalsAccountDeletedSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<GoalsAccountDeletedConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var client = serviceProvider.GetService<ServiceBusClient>();
        if (client is null || string.IsNullOrWhiteSpace(options.Value.TopicName) || string.IsNullOrWhiteSpace(options.Value.SubscriptionName))
        {
            logger.LogWarning("{Section} is not configured: Goals account-deleted consumer will stay idle.", GoalsAccountDeletedSubscriptionOptions.SectionName);
            return;
        }

        await using var processor = client.CreateProcessor(options.Value.TopicName, options.Value.SubscriptionName);
        processor.ProcessMessageAsync += ProcessAsync;
        processor.ProcessErrorAsync += args =>
        {
            logger.LogError(args.Exception, "{Section} consumer error ({Source}).", GoalsAccountDeletedSubscriptionOptions.SectionName, args.ErrorSource);
            return Task.CompletedTask;
        };

        await processor.StartProcessingAsync(stoppingToken);
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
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
            if (deleted is not null)
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IGoalsDataEraser>().EraseAsync(deleted.Id, args.CancellationToken);
            }
        }

        await args.CompleteMessageAsync(args.Message, args.CancellationToken);
    }
}
