namespace Andor.Communications.Domain.Notifications;

public enum NotificationStatus
{
    Pending = 0,
    Sent = 1,
    PartiallySent = 2,
    Failed = 3,
    Skipped = 4,
}

public enum DeliveryStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2,
    Skipped = 3,
}
