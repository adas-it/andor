using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.Service.Consumers;

/// <summary>
/// "request-account-creation" payload. For a sign-up from an invite link (Epic #278) <paramref name="InviteId"/> is the
/// invite to accept for the new user and <paramref name="SkipPersonalAccount"/> leaves out the personal account; an older
/// sender omits both and gets the personal account only.
/// </summary>
internal sealed record AccountProvisioningRequestedMessage(Guid UserId, string Email, string Name, Guid? InviteId = null,
    bool SkipPersonalAccount = false, string? Country = null);

/// <summary>
/// Deliberately its own connection, separate from any other Service Bus config in this app: this
/// queue is meant to carry a Listen-only SAS scoped to just "request-account-creation", not the
/// broader credential this service's own event publishing uses.
/// </summary>
public sealed class AccountProvisioningQueueOptions
{
    public const string SectionName = "AccountProvisioningQueue";

    public string? FullyQualifiedNamespace { get; set; }
    public string? ConnectionString { get; set; }
    public string QueueName { get; set; } = string.Empty;
}

/// <summary>
/// Consumes the dedicated "request-account-creation" queue — published by
/// <c>Andor.Users.Service</c> right after it provisions a User — and auto-creates a personal
/// Account for the newly verified user. Replaces the old "user-verified-events" topic
/// subscription: this queue is single-purpose, so there's no envelope/event-name gate to check
/// before deserializing. Failures are never swallowed: see <see cref="AccountProvisioningOutcome"/> for when a message
/// is completed, retried (abandoned) or dead-lettered.
/// </summary>
public sealed class AccountProvisioningConsumer : BackgroundService
{
    private readonly ServiceBusProcessor _processor;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AccountProvisioningConsumer> _logger;

    public const string ClientKey = "AccountProvisioningQueue";

    public AccountProvisioningConsumer(
        [FromKeyedServices(ClientKey)] ServiceBusClient client,
        IOptions<AccountProvisioningQueueOptions> options,
        IServiceScopeFactory scopeFactory,
        ILogger<AccountProvisioningConsumer> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(options.Value.QueueName))
        {
            throw new InvalidOperationException("AccountProvisioningQueue:QueueName must be configured.");
        }

        // Settled explicitly in ProcessMessageAsync; an unhandled exception abandons the message (retry).
        _processor = client.CreateProcessor(options.Value.QueueName, new ServiceBusProcessorOptions { AutoCompleteMessages = false });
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
            // Expected on shutdown: the stopping token was cancelled.
        }
        finally
        {
            await _processor.StopProcessingAsync(CancellationToken.None);
        }
    }

    private async Task ProcessMessageAsync(ProcessMessageEventArgs args)
    {
        AccountProvisioningRequestedMessage? message;
        try
        {
            message = args.Message.Body.ToObjectFromJson<AccountProvisioningRequestedMessage>();
        }
        catch (System.Text.Json.JsonException)
        {
            message = null;
        }

        using var scope = _scopeFactory.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<AccountProvisioningHandler>();
        var result = await handler.HandleAsync(message, args.CancellationToken);

        switch (result.Outcome)
        {
            case AccountProvisioningOutcome.Created:
            case AccountProvisioningOutcome.AlreadyProvisioned:
                await args.CompleteMessageAsync(args.Message, args.CancellationToken);
                break;
            case AccountProvisioningOutcome.Retry:
                _logger.LogWarning("Account provisioning will be retried (delivery {Count}): {Reason}",
                    args.Message.DeliveryCount, result.Reason);
                await args.AbandonMessageAsync(args.Message, cancellationToken: args.CancellationToken);
                break;
            default:
                _logger.LogError("Account provisioning message dead-lettered: {Reason}", result.Reason);
                await args.DeadLetterMessageAsync(args.Message, "Account provisioning failed", result.Reason,
                    args.CancellationToken);
                break;
        }
    }

    private Task ProcessErrorAsync(ProcessErrorEventArgs args)
    {
        _logger.LogError(args.Exception, "Error processing account provisioning message.");
        return Task.CompletedTask;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // Let ExecuteAsync's finally block call StopProcessingAsync on a still-live processor
        // before we dispose it; disposing first races the message pump and disposes its
        // internal SemaphoreSlim out from under it, crashing the host on shutdown.
        await base.StopAsync(cancellationToken);
        await _processor.DisposeAsync();
    }
}
