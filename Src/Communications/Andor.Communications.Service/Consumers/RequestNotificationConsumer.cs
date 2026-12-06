using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace Andor.Communications.Service.Consumers;

public sealed class RequestNotificationQueueOptions
{
    public const string SectionName = "RequestNotificationQueue";

    /// <summary>Default "request-notification"; empty turns the consumer off.</summary>
    public string QueueName { get; set; } = "request-notification";
}

/// <summary>
/// Consumes "request-notification": other modules (Onboarding's e-mails, Accounts' upgrade requests, spec
/// avisos-limite §2) ask for a notice by notification type key, in the shape of <see cref="RequestNotificationInput"/>.
/// The type and its templates are data of the Admin portal (e.g. <c>account.upgrade_requested</c>). A recipient not
/// yet synced from Users is retried; any other failure (unknown type, for one) is dead-lettered.
/// </summary>
public sealed class RequestNotificationConsumer : BackgroundService
{
    private readonly ServiceBusProcessor? _processor;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RequestNotificationConsumer> _logger;

    public RequestNotificationConsumer(ServiceBusClient client, IOptions<RequestNotificationQueueOptions> options, IServiceScopeFactory scopeFactory,
        ILogger<RequestNotificationConsumer> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        if (string.IsNullOrWhiteSpace(options.Value.QueueName))
        {
            return;
        }

        _processor = client.CreateProcessor(options.Value.QueueName);
        _processor.ProcessMessageAsync += ProcessMessageAsync;
        _processor.ProcessErrorAsync += ProcessErrorAsync;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_processor is null)
        {
            return;
        }

        await _processor.StartProcessingAsync(stoppingToken);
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
            await _processor.StopProcessingAsync(CancellationToken.None);
        }
    }

    private async Task ProcessMessageAsync(ProcessMessageEventArgs args)
    {
        var input = args.Message.Body.ToObjectFromJson<RequestNotificationInput>()
            ?? throw new InvalidOperationException("The service bus message body is empty.");
        using var scope = _scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<INotificationRequestService>();
        var result = await service.RequestAsync(input with { IdempotencyKey = input.IdempotencyKey ?? $"request-notification:{args.Message.MessageId}" },
            Guid.Empty, args.CancellationToken);
        if (result.IsSuccess)
        {
            await args.CompleteMessageAsync(args.Message, args.CancellationToken);
            return;
        }

        _logger.LogError("Notification request of type {Type} failed: {Errors}", input.Type,
            string.Join("; ", result.Errors.Select(e => e.Message)));
        if (result.Errors.Any(e => e.Code == RequestCommunicationErrors.RecipientNotFound().Code))
        {
            // Service Bus redelivers and dead-letters on its own once the delivery count is exhausted.
            await args.AbandonMessageAsync(args.Message, cancellationToken: args.CancellationToken);
            return;
        }

        await args.DeadLetterMessageAsync(args.Message, "request-failed", cancellationToken: args.CancellationToken);
    }

    private Task ProcessErrorAsync(ProcessErrorEventArgs args)
    {
        _logger.LogError(args.Exception, "request-notification processor error on {Entity}", args.EntityPath);
        return Task.CompletedTask;
    }
}
