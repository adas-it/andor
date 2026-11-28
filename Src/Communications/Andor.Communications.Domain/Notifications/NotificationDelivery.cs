using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.SeedWork;

namespace Andor.Communications.Domain.Notifications;

/// <summary>
/// The delivery of a notification on one channel. Each channel is tracked separately so a retry only
/// re-attempts channels that have not been delivered yet.
/// </summary>
public class NotificationDelivery : Entity<NotificationDeliveryId>
{
    public const int LastErrorMaxLength = 1000;

    public NotificationId NotificationId { get; private set; }
    public NotificationChannel Channel { get; private set; }
    public DeliveryStatus Status { get; private set; }
    public NotificationTemplateId? TemplateId { get; private set; }
    public string? Variant { get; private set; }
    public int Attempts { get; private set; }
    public string? LastError { get; private set; }
    public DateTime? SentAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    private NotificationDelivery()
    {
        Channel = NotificationChannel.Undefined;
    }

    internal NotificationDelivery(NotificationId notificationId, NotificationChannel channel)
    {
        Id = NotificationDeliveryId.New();
        NotificationId = notificationId;
        Channel = channel;
        Status = DeliveryStatus.Pending;
    }

    public bool NeedsDelivery => Status is DeliveryStatus.Pending or DeliveryStatus.Failed;

    internal void MarkSent(NotificationTemplateId templateId, string variant, DateTime utcNow)
    {
        Attempts++;
        Status = DeliveryStatus.Sent;
        TemplateId = templateId;
        Variant = variant;
        LastError = null;
        SentAt = utcNow;
        UpdatedAt = utcNow;
    }

    internal void MarkSentWithoutTemplate(DateTime utcNow)
    {
        Attempts++;
        Status = DeliveryStatus.Sent;
        Variant = "test";
        LastError = null;
        SentAt = utcNow;
        UpdatedAt = utcNow;
    }

    internal void MarkFailed(string error, NotificationTemplateId? templateId, string? variant, DateTime utcNow)
    {
        Attempts++;
        Status = DeliveryStatus.Failed;
        TemplateId = templateId;
        Variant = variant;
        LastError = Truncate(error);
        UpdatedAt = utcNow;
    }

    internal void MarkSkipped(string reason, DateTime utcNow)
    {
        Status = DeliveryStatus.Skipped;
        LastError = Truncate(reason);
        UpdatedAt = utcNow;
    }

    internal void Reset(DateTime utcNow)
    {
        Status = DeliveryStatus.Pending;
        UpdatedAt = utcNow;
    }

    private static string Truncate(string value)
        => value.Length <= LastErrorMaxLength ? value : value[..LastErrorMaxLength];
}
