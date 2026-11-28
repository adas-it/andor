using Andor.Communications.Domain.Errors;
using Andor.Communications.Domain.Events;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;
using System.Text.Json;

namespace Andor.Communications.Domain.Notifications;

/// <summary>
/// A logical notice to one recipient (e.g. a <c>welcome</c> after <c>user_created</c>). It is created once
/// per request and fanned out into one <see cref="NotificationDelivery"/> per channel.
/// </summary>
public class Notification : AggregateRoot<NotificationId>
{
    public const int IdempotencyKeyMaxLength = 200;
    public const int TriggerMaxLength = 100;
    public const int EmailMaxLength = 320;

    public NotificationTypeId NotificationTypeId { get; private set; }
    public string TypeKey { get; private set; }
    public RecipientId? RecipientId { get; private set; }
    public string? RecipientEmail { get; private set; }
    public string ContentLanguage { get; private set; }
    public string? RequestedVariant { get; private set; }
    public string ValuesJson { get; private set; }
    public string IdempotencyKey { get; private set; }
    public string? Trigger { get; private set; }
    public NotificationStatus Status { get; private set; }
    /// <summary>True for admin "Send a test" notifications, which carry their own content instead of resolving a template.</summary>
    public bool IsTest { get; private set; }
    public string? TestContentJson { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public ICollection<NotificationDelivery> Deliveries { get; private set; }

    public IReadOnlyDictionary<string, string> Values
        => JsonSerializer.Deserialize<Dictionary<string, string>>(ValuesJson) ?? [];

    private Notification()
    {
        TypeKey = string.Empty;
        ContentLanguage = string.Empty;
        ValuesJson = "{}";
        IdempotencyKey = string.Empty;
        Deliveries = [];
    }

    public static (DomainResult, Notification?) New(
        NotificationType type,
        IEnumerable<NotificationChannel> channels,
        RecipientId? recipientId,
        string? recipientEmail,
        string contentLanguage,
        IReadOnlyDictionary<string, string>? values,
        string? requestedVariant,
        string idempotencyKey,
        string? trigger,
        DateTime utcNow)
    {
        var errors = new List<Andor.Foundation.Domain.ValuesObjects.Notification>();
        var channelList = channels.Distinct().ToList();

        if (channelList.Count == 0)
        {
            errors.Add(new(nameof(Deliveries), "The notification type has no enabled channel for this request.",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyKeyMaxLength)
        {
            errors.Add(new(nameof(IdempotencyKey), $"Idempotency key is required (max {IdempotencyKeyMaxLength}).",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        if (recipientId is null && string.IsNullOrWhiteSpace(recipientEmail))
        {
            errors.Add(new(nameof(RecipientEmail), "A recipient is required.",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        if (errors.Count != 0)
        {
            return (DomainResult.Failure(errors: errors), null);
        }

        var notification = new Notification
        {
            Id = NotificationId.New(),
            NotificationTypeId = type.Id,
            TypeKey = type.Key,
            RecipientId = recipientId,
            RecipientEmail = string.IsNullOrWhiteSpace(recipientEmail) ? null : recipientEmail.Trim(),
            ContentLanguage = (contentLanguage ?? string.Empty).Trim(),
            RequestedVariant = string.IsNullOrWhiteSpace(requestedVariant) ? null : requestedVariant.Trim(),
            ValuesJson = JsonSerializer.Serialize(values ?? new Dictionary<string, string>()),
            IdempotencyKey = idempotencyKey.Trim(),
            Trigger = string.IsNullOrWhiteSpace(trigger) ? null : trigger.Trim(),
            Status = NotificationStatus.Pending,
            CreatedAt = utcNow,
        };

        foreach (var channel in channelList)
        {
            var delivery = new NotificationDelivery(notification.Id, channel);
            var missing = notification.MissingRecipientData(channel);
            if (missing is not null)
            {
                delivery.MarkSkipped(missing, utcNow);
            }

            notification.Deliveries.Add(delivery);
        }

        notification.RecalculateStatus(utcNow);
        return (DomainResult.Success(), notification);
    }

    /// <summary>
    /// Marks this notification as a test send. The content (subject/body per channel) is the editor's
    /// working copy, so unpublished drafts can be tried without touching the published templates.
    /// </summary>
    public void MarkAsTest(IReadOnlyDictionary<string, TestChannelContent> contentByChannel)
    {
        IsTest = true;
        TestContentJson = JsonSerializer.Serialize(contentByChannel);
    }

    public TestChannelContent? TestContentFor(NotificationChannel channel)
    {
        if (!IsTest || string.IsNullOrEmpty(TestContentJson))
        {
            return null;
        }

        var map = JsonSerializer.Deserialize<Dictionary<string, TestChannelContent>>(TestContentJson);
        return map is not null && map.TryGetValue(channel.Name, out var content) ? content : null;
    }

    /// <summary>Asks the outbox to enqueue delivery in the same transaction as the notification.</summary>
    public void RequestDispatch(Guid userId)
    {
        if (Deliveries.Any(d => d.NeedsDelivery))
        {
            RaiseDomainEvent(NotificationDispatchRequested.From(this, userId));
        }
    }

    public void MarkDeliverySent(NotificationDelivery delivery, NotificationTemplate template, DateTime utcNow)
    {
        delivery.MarkSent(template.Id, template.Variant, utcNow);
        RecalculateStatus(utcNow);
    }

    public void MarkTestDeliverySent(NotificationDelivery delivery, DateTime utcNow)
    {
        delivery.MarkSentWithoutTemplate(utcNow);
        RecalculateStatus(utcNow);
    }

    public void MarkDeliveryFailed(NotificationDelivery delivery, string error, NotificationTemplate? template, DateTime utcNow)
    {
        delivery.MarkFailed(error, template?.Id, template?.Variant, utcNow);
        RecalculateStatus(utcNow);
    }

    public void MarkDeliverySkipped(NotificationDelivery delivery, string reason, DateTime utcNow)
    {
        delivery.MarkSkipped(reason, utcNow);
        RecalculateStatus(utcNow);
    }

    /// <summary>Re-queues failed deliveries only; deliveries already sent are never repeated.</summary>
    public bool PrepareRetry(DateTime utcNow)
    {
        var failed = Deliveries.Where(d => d.Status == DeliveryStatus.Failed).ToList();
        failed.ForEach(d => d.Reset(utcNow));
        if (failed.Count != 0)
        {
            RecalculateStatus(utcNow);
        }

        return failed.Count != 0;
    }

    public string? MissingRecipientData(NotificationChannel channel)
    {
        if (channel == NotificationChannel.Email && string.IsNullOrWhiteSpace(RecipientEmail))
        {
            return "Recipient has no email address.";
        }

        if ((channel == NotificationChannel.InApp || channel == NotificationChannel.Push) && RecipientId is null)
        {
            return $"Channel {channel.Name} requires a registered recipient.";
        }

        return null;
    }

    private void RecalculateStatus(DateTime utcNow)
    {
        var statuses = Deliveries.Select(d => d.Status).ToList();
        var sent = statuses.Count(s => s == DeliveryStatus.Sent);
        var failed = statuses.Count(s => s == DeliveryStatus.Failed);
        var pending = statuses.Count(s => s == DeliveryStatus.Pending);

        Status = (sent, failed, pending) switch
        {
            (_, _, > 0) => NotificationStatus.Pending,
            (> 0, 0, 0) => NotificationStatus.Sent,
            (> 0, > 0, 0) => NotificationStatus.PartiallySent,
            (0, > 0, 0) => NotificationStatus.Failed,
            _ => NotificationStatus.Skipped,
        };
        UpdatedAt = utcNow;
    }
}

public sealed record TestChannelContent(string Subject, string Body);
