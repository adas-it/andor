using System.Threading.Channels;

namespace Andor.Foundation.Infrastructure.Outbox;

/// <summary>
/// Wakes the <see cref="OutboxDispatcher"/> of this process when a save adds Outbox rows, so they are published right
/// away instead of at the next poll. The save does not wait for the publishing, and the dispatcher stays the only one
/// that publishes. It holds at most one pending signal: any number of saves while it is busy become one more cycle.
/// </summary>
public sealed class OutboxSignal
{
    private readonly Channel<bool> _pending =
        Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public void Notify() => _ = _pending.Writer.TryWrite(true);

    /// <summary>True when signaled, false when the timeout passed without a signal.</summary>
    public async Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (_pending.Reader.TryRead(out _))
        {
            return true;
        }

        using var expiry = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        expiry.CancelAfter(timeout);
        try
        {
            _ = await _pending.Reader.ReadAsync(expiry.Token);
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
