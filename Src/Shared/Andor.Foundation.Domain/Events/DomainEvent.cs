namespace Andor.Foundation.Domain.Events;

/// <summary>
/// Base of every domain event. Saved to the module's Outbox in the same transaction as the aggregate and published
/// with the event's type name as the Service Bus subject; consumers read these fields from the JSON body.
/// </summary>
public record DomainEvent
{
    /// <summary>Unique id of this occurrence (idempotency on the consumer side).</summary>
    public Guid EventId { get; init; } = Guid.NewGuid();

    /// <summary>When the event was raised (UTC).</summary>
    public DateTime EventDate { get; init; } = DateTime.UtcNow;

    /// <summary>Who caused it; <see cref="Guid.Empty"/> for system work (jobs, consumers).</summary>
    public Guid UserId { get; init; }

    /// <summary>Id of the aggregate that raised it (for the Accounts events: the account).</summary>
    public Guid Id { get; init; }

    /// <summary>Type name of the event, the same value as the Service Bus subject.</summary>
    public string EventName { get; init; } = string.Empty;
}
