using System.Text.Json;
using Andor.Communications.Application.Interfaces;
using Azure.Messaging.ServiceBus;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace Andor.Communications.External;

/// <summary>
/// Delivery side of the "send-communication" queue. The payload is <c>{ "NotificationId": ... }</c>, raised by
/// <c>NotificationDispatchRequested</c> through the Communications outbox. The stored notification is dispatched;
/// only its pending or failed channel deliveries are attempted, so a redelivered or abandoned message never
/// repeats a channel that was already sent.
/// </summary>
public class SendCommunicationFunction(
    INotificationDispatcher dispatcher,
    IMemoryCache cache,
    ILogger<SendCommunicationFunction> logger)
{
    [Function(nameof(SendCommunicationFunction))]
    public async Task Run(
        // Queue name from the "SendCommunicationQueueName" app setting: send-communication-dev locally
        // (local.settings.json), send-communication on the production Function App.
        [ServiceBusTrigger("%SendCommunicationQueueName%", Connection = "ServiceBusConnection")]
        ServiceBusReceivedMessage message,
        ServiceBusMessageActions messageActions,
        CancellationToken cancellationToken)
    {
        var dedupeKey = $"send-communication:processed:{message.MessageId}";

        if (cache.TryGetValue(dedupeKey, out _))
        {
            logger.LogInformation("Message {MessageId} already processed, skipping.", message.MessageId);
            await messageActions.CompleteMessageAsync(message, cancellationToken);
            return;
        }

        try
        {
            if (!TryReadNotificationId(message.Body, out var notificationId))
            {
                logger.LogError("Message {MessageId} has no NotificationId.", message.MessageId);
                await messageActions.DeadLetterMessageAsync(message, deadLetterReason: "invalid-payload",
                    cancellationToken: cancellationToken);
                return;
            }

            if (!await DispatchAsync(notificationId, cancellationToken))
            {
                await messageActions.AbandonMessageAsync(message, cancellationToken: cancellationToken);
                return;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to process communication request {MessageId}.", message.MessageId);
            await messageActions.AbandonMessageAsync(message, cancellationToken: cancellationToken);
            return;
        }

        cache.Set(dedupeKey, true, TimeSpan.FromHours(1));

        await messageActions.CompleteMessageAsync(message, cancellationToken);
    }

    private async Task<bool> DispatchAsync(Guid notificationId, CancellationToken cancellationToken)
    {
        var result = await dispatcher.DispatchAsync(notificationId, cancellationToken);
        if (result.IsSuccess)
        {
            return true;
        }

        logger.LogError("Notification {NotificationId} not fully delivered: {Errors}.",
            notificationId, string.Join("; ", result.Errors.Select(e => e.Message)));
        return false;
    }

    internal static bool TryReadNotificationId(BinaryData body, out Guid notificationId)
    {
        notificationId = Guid.Empty;
        try
        {
            using var document = JsonDocument.Parse(body);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (string.Equals(property.Name, "NotificationId", StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.String
                    && property.Value.TryGetGuid(out notificationId))
                {
                    return true;
                }
            }
        }
        catch (JsonException)
        {
            // Not the expected JSON: fall through to the empty result.
        }

        return false;
    }
}