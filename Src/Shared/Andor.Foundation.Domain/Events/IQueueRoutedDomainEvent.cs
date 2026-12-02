namespace Andor.Foundation.Domain.Events;

/// <summary>
/// Opts a <see cref="DomainEvent"/> into point-to-point queue delivery instead of the default
/// topic broadcast when the Outbox dispatches it. Domain events that don't implement this are
/// unaffected and keep going to the module's topic exactly as before.
/// </summary>
public interface IQueueRoutedDomainEvent
{
    /// <summary>
    /// Logical queue key, not the physical name: the Outbox sends to <c>ServiceBus:Queues:{QueueName}</c> (whose
    /// <c>QueueName</c> differs per environment, e.g. <c>request-notification-dev</c>), or to the module's default
    /// <c>ServiceBus:QueueName</c> when no queue is configured under that key.
    /// </summary>
    string QueueName { get; }
}
