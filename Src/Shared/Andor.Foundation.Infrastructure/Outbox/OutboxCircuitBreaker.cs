using System.Net.Sockets;
using System.Net.WebSockets;
using Azure.Messaging.ServiceBus;

namespace Andor.Foundation.Infrastructure.Outbox;

/// <summary>
/// Stops the <see cref="OutboxDispatcher"/> from insisting on a broker that cannot be reached. After
/// <see cref="FailuresToOpen"/> connection failures in a row it opens for <see cref="OpenFor"/>; then one message is
/// tried: success closes it, another connection failure opens it again. Failures of a single message (unknown type,
/// missing queue...) do not count. Only the dispatcher loop uses it, so it is not thread safe.
/// </summary>
public sealed class OutboxCircuitBreaker(TimeProvider? clock = null)
{
    public const int FailuresToOpen = 3;

    public static readonly TimeSpan OpenFor = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private int _failures;
    private DateTimeOffset? _openedOn;

    /// <summary>Nothing is published while this is true.</summary>
    public bool IsOpen => RemainingOpenTime > TimeSpan.Zero;

    /// <summary>The open time is over and nothing proved yet that the broker is back: try a single message.</summary>
    public bool IsProbing => _openedOn is not null && !IsOpen;

    public TimeSpan RemainingOpenTime
        => _openedOn is { } openedOn && openedOn + OpenFor - _clock.GetUtcNow() is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero;

    /// <summary>The broker answered.</summary>
    public void Succeeded()
    {
        _failures = 0;
        _openedOn = null;
    }

    /// <returns>True when this connection failure opened the circuit.</returns>
    public bool ConnectionFailed()
    {
        _failures++;
        if (_openedOn is null && _failures < FailuresToOpen)
        {
            return false;
        }

        _openedOn = _clock.GetUtcNow();
        return true;
    }

    /// <summary>True when the broker could not be reached, as opposed to something wrong with the message itself.</summary>
    public static bool IsConnectionFailure(Exception exception) => exception switch
    {
        ServiceBusException serviceBus => serviceBus.IsTransient,
        TimeoutException or SocketException or WebSocketException or OperationCanceledException => true,
        { InnerException: { } inner } => IsConnectionFailure(inner),
        _ => false,
    };
}
