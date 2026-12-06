using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Application;

public static class NotificationMapperExtensions
{
    public static KeyValuePair<int, string> ToKeyValue(this NotificationCategory category)
        => new(category.Key, category.Name);

    public static NotificationTypeSummaryOutput ToSummaryOutput(this NotificationType type)
        => new(
            type.Id.Value,
            type.Key,
            type.Name,
            type.Category.ToKeyValue(),
            type.GetChannels().Select(c => c.Name).ToList(),
            type.Templates.Count,
            type.SelectionRules.Count,
            type.CreatedAt,
            type.UpdatedAt,
            type.PublishedVersion,
            type.HasDraft,
            type.PublishedAt,
            type.LastChangedBy,
            type.LastChangedAt,
            type.WorkingCopy().Entries.Where(e => e.Enabled)
                .Select(e => e.Language.ToLowerInvariant()).Distinct().Order().ToList(),
            type.WorkingCopy().Entries.Where(e => e.Enabled)
                .Select(e => e.Channel).Distinct().ToList());

    public static NotificationTypeOutput ToOutput(this NotificationType type, DateTime utcNow)
        => new(
            type.Id.Value,
            type.Key,
            type.Name,
            type.Category.ToKeyValue(),
            type.GetChannels().Select(c => c.Name).ToList(),
            type.Templates
                .OrderBy(t => t.Channel.Key)
                .ThenBy(t => t.ContentLanguage)
                .ThenByDescending(t => t.IsDefault)
                .ThenBy(t => t.Variant)
                .Select(t => t.ToOutput())
                .ToList(),
            type.SelectionRules
                .OrderByDescending(r => r.Priority)
                .ThenBy(r => r.CreatedAt)
                .Select(r => r.ToOutput(utcNow))
                .ToList(),
            type.CreatedAt,
            type.UpdatedAt,
            type.PublishedVersion,
            type.HasDraft);

    public static NotificationTemplateOutput ToOutput(this NotificationTemplate template)
        => new(
            template.Id.Value,
            template.Channel.Name,
            template.Variant,
            template.ContentLanguage,
            template.Subject,
            template.Body,
            template.IsDefault,
            template.CreatedAt,
            template.PreviewText);

    public static TemplateSelectionRuleOutput ToOutput(this TemplateSelectionRule rule, DateTime utcNow)
        => new(
            rule.Id.Value,
            rule.Name,
            rule.Variant,
            rule.Channel?.Name,
            rule.StartMonth,
            rule.StartDay,
            rule.EndMonth,
            rule.EndDay,
            rule.Priority,
            rule.Enabled,
            rule.Enabled && rule.AppliesTo(rule.Channel ?? NotificationChannel.Email, utcNow));

    public static NotificationOutput ToOutput(this Notification notification)
        => new(
            notification.Id.Value,
            notification.NotificationTypeId.Value,
            notification.TypeKey,
            notification.RecipientId?.Value,
            notification.RecipientEmail,
            notification.ContentLanguage,
            notification.Status.ToWire(),
            notification.Trigger,
            notification.IdempotencyKey,
            notification.CreatedAt,
            notification.UpdatedAt,
            notification.Deliveries
                .OrderBy(d => d.Channel.Key)
                .Select(d => d.ToOutput())
                .ToList());

    public static NotificationDeliveryOutput ToOutput(this NotificationDelivery delivery)
        => new(
            delivery.Id.Value,
            delivery.Channel.Name,
            delivery.Status.ToWire(),
            delivery.Variant,
            delivery.TemplateId?.Value,
            delivery.Attempts,
            delivery.LastError,
            delivery.SentAt,
            delivery.UpdatedAt);

    public static NotificationAcceptedOutput ToAcceptedOutput(this Notification notification, bool duplicate)
        => new(
            notification.Id.Value,
            notification.Status.ToWire(),
            duplicate,
            notification.Deliveries.OrderBy(d => d.Channel.Key).Select(d => d.ToOutput()).ToList());

    public static string ToWire(this NotificationStatus status) => status switch
    {
        NotificationStatus.Pending => "pending",
        NotificationStatus.Sent => "sent",
        NotificationStatus.PartiallySent => "partially_sent",
        NotificationStatus.Failed => "failed",
        NotificationStatus.Skipped => "skipped",
        _ => status.ToString().ToLowerInvariant(),
    };

    public static string ToWire(this DeliveryStatus status) => status switch
    {
        DeliveryStatus.Pending => "pending",
        DeliveryStatus.Sent => "sent",
        DeliveryStatus.Failed => "failed",
        DeliveryStatus.Skipped => "skipped",
        _ => status.ToString().ToLowerInvariant(),
    };

    public static NotificationTypeEditorOutput ToEditorOutput(this NotificationType type)
    {
        var copy = type.WorkingCopy();
        return new NotificationTypeEditorOutput(
            type.Id.Value,
            type.Key,
            copy.Name,
            type.Category.ToKeyValue(),
            type.PublishedVersion,
            type.PublishedAt,
            type.HasDraft,
            type.LastChangedBy,
            type.LastChangedAt,
            copy.Entries
                .Select(e => new TemplateDraftEntryDto(e.Channel, e.Language, e.Variant, e.Subject, e.PreviewText,
                    e.Body, e.Enabled))
                .ToList(),
            type.GetChannels().Select(c => c.Name).ToList());
    }
}
