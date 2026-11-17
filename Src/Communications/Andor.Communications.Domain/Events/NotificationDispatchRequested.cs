using Andor.Communications.Domain.Notifications;
using Andor.Foundation.Domain.Events;

namespace Andor.Communications.Domain.Events;

/// <summary>
/// Raised when a notification is ready to be delivered. It is routed to the send queue through the
/// outbox, so the enqueue commits with the notification row.
/// </summary>
public record NotificationDispatchRequested : DomainEvent, IQueueRoutedDomainEvent
{
    public const string Queue = "send-communication";

    public Guid NotificationId { get; init; }
    public string TypeKey { get; init; } = "";

    public string QueueName => Queue;

    public static NotificationDispatchRequested From(Notification notification, Guid userId)
        => new NotificationDispatchRequested() with
        {
            Id = notification.Id,
            NotificationId = notification.Id,
            TypeKey = notification.TypeKey,
            UserId = userId,
            EventName = nameof(NotificationDispatchRequested),
        };
}
