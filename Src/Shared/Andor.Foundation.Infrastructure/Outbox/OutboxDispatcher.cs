using System.Text.Json;
using Andor.Foundation.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry;

namespace Andor.Foundation.Infrastructure.Outbox;

/// <summary>
/// Generic background dispatcher that implements the "relay" side of the transactional
/// Outbox pattern. It polls every Outbox source exposed by the registered
/// <see cref="IOutboxContextProvider"/> instances and publishes pending messages to the
/// broker via <see cref="IMessageSenderInterface"/>. Being module-agnostic, it lives in
/// Foundation and can be reused by any module that persists <see cref="OutboxMessage"/>.
/// </summary>
public sealed class OutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    OutboxSignal signal,
    OutboxCircuitBreaker breaker,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(5);
    private const int BatchSize = 20;
    private const int MaxAttempts = 10;

    /// <summary>One publish never holds the queue longer than this, whatever the SDK retries would take.</summary>
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The wait after each failure (the last one repeats): about 16 hours until the message is given up.</summary>
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(4), TimeSpan.FromHours(8),
    ];

    public static TimeSpan RetryDelayAfter(int attempts) => RetryDelays[Math.Clamp(attempts, 1, RetryDelays.Length) - 1];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Outbox dispatcher started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            var more = false;
            try
            {
                more = await ProcessAllSourcesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error during outbox dispatch cycle.");
            }

            if (more)
            {
                continue; // a full batch went out: there may be more waiting
            }

            try
            {
                if (breaker.IsOpen)
                {
                    // signals do not shorten this: nothing is published until the circuit lets one message through
                    await Task.Delay(TimeSpan.FromTicks(Math.Min(breaker.RemainingOpenTime.Ticks, TimeSpan.TicksPerSecond)), stoppingToken);
                }
                else
                {
                    // the poll is the safety net: retries, rows of other processes and signals raised before a commit
                    _ = await signal.WaitAsync(PollingInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        logger.LogInformation("Outbox dispatcher stopping.");
    }

    /// <returns>True when some source published a full batch.</returns>
    private async Task<bool> ProcessAllSourcesAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();

        var providers = scope.ServiceProvider.GetServices<IOutboxContextProvider>();
        var sender = scope.ServiceProvider.GetRequiredService<IMessageSenderInterface>();

        var more = false;
        foreach (var provider in providers)
        {
            foreach (var context in provider.CreateContexts())
            {
                cancellationToken.ThrowIfCancellationRequested();

                await using (context)
                {
                    more |= await ProcessContextAsync(context, sender, cancellationToken);
                }
            }
        }

        return more;
    }

    /// <summary>
    /// The poll runs every few seconds in every service and almost always finds nothing, so it is left out of
    /// telemetry (it would dominate the Application Insights bill). Publishing what it finds is still traced, and a
    /// failing poll is still logged by the loop.
    /// </summary>
    private static async Task<List<OutboxMessage>> LoadPendingAsync(PrincipalContext context, int take, CancellationToken cancellationToken)
    {
        using var _ = SuppressInstrumentationScope.Begin();

        var now = DateTimeOffset.UtcNow;
        return await context.OutboxMessages
            .Where(m => m.ProcessedOn == null && m.Attempts < MaxAttempts && (m.NextAttemptOn == null || m.NextAttemptOn <= now))
            // a message that failed goes back in line from when it is due, so it cannot keep the others waiting
            .OrderBy(m => m.NextAttemptOn ?? m.OccurredOn)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    /// <returns>True when there may be more to publish right away.</returns>
    private async Task<bool> ProcessContextAsync(
        PrincipalContext context,
        IMessageSenderInterface sender,
        CancellationToken cancellationToken)
    {
        if (breaker.IsOpen)
        {
            return false;
        }

        var probing = breaker.IsProbing;
        var take = probing ? 1 : BatchSize;
        var pending = await LoadPendingAsync(context, take, cancellationToken);

        if (pending.Count == 0)
        {
            return false;
        }

        var failed = false;

        foreach (var message in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await PublishAsync(sender, message, cancellationToken);

                message.ProcessedOn = DateTimeOffset.UtcNow;
                message.Error = null;

                if (probing)
                {
                    logger.LogInformation("The message broker is back: outbox publishing resumed.");
                }

                breaker.Succeeded();
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                failed = true;
                message.Error = ex.Message.Length > 2048 ? ex.Message[..2048] : ex.Message;

                if (OutboxCircuitBreaker.IsConnectionFailure(ex) && breaker.ConnectionFailed())
                {
                    // the broker's fault, not the message's: no attempt is spent
                    message.NextAttemptOn = DateTimeOffset.UtcNow + OutboxCircuitBreaker.OpenFor;
                    logger.LogWarning(ex, "The message broker cannot be reached: outbox publishing paused for {Pause}.",
                        OutboxCircuitBreaker.OpenFor);
                    break;
                }

                message.Attempts++;
                message.NextAttemptOn = DateTimeOffset.UtcNow + RetryDelayAfter(message.Attempts);

                logger.LogError(
                    ex,
                    "Failed to publish outbox message {MessageId} (attempt {Attempt}).",
                    message.Id,
                    message.Attempts);
            }
        }

        _ = await context.SaveChangesAsync(cancellationToken);

        // a successful probe goes straight on to the rest of the queue
        return !failed && (probing || pending.Count == take);
    }

    private static async Task PublishAsync(IMessageSenderInterface sender, OutboxMessage message, CancellationToken cancellationToken)
    {
        var eventType = Type.GetType(message.Type)
            ?? throw new InvalidOperationException($"Could not resolve outbox message type '{message.Type}'.");

        var payload = JsonSerializer.Deserialize(message.Content, eventType)
            ?? throw new InvalidOperationException($"Could not deserialize outbox message '{message.Id}'.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SendTimeout);

        var messageId = message.Id.ToString("N");
        await (message.TargetQueue is null
            ? sender.PubSubSendAsync(payload, messageId, timeout.Token)
            : sender.RoutedQueueSendAsync(message.TargetQueue, payload, messageId, timeout.Token));
    }
}
