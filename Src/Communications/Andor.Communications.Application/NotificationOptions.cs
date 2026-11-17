namespace Andor.Communications.Application;

public enum NotificationDispatchMode
{
    /// <summary>Persist the notification and let the outbox enqueue it on "send-communication".</summary>
    Queue,

    /// <summary>Deliver in the request (local development, tests, or no Service Bus).</summary>
    InProcess,
}

public sealed class NotificationOptions
{
    public const string SectionName = "Notifications";

    public NotificationDispatchMode DispatchMode { get; set; } = NotificationDispatchMode.Queue;
}
