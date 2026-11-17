using Andor.Foundation.Contracts.Results;

namespace Andor.Communications.Contracts.Responses;

internal sealed record NotificationErrorCodes : ApplicationErrorCode
{
    private NotificationErrorCodes(int original) : base(original)
    {
    }

    public static readonly NotificationErrorCodes TypeNotFound = new(14_000);
    public static readonly NotificationErrorCodes Validation = new(14_001);
    public static readonly NotificationErrorCodes TemplateNotFound = new(14_002);
    public static readonly NotificationErrorCodes SelectionRuleNotFound = new(14_003);
    public static readonly NotificationErrorCodes DuplicateKey = new(14_004);
    public static readonly NotificationErrorCodes DuplicateTemplate = new(14_005);
    public static readonly NotificationErrorCodes NotificationNotFound = new(14_006);
    public static readonly NotificationErrorCodes InvalidChannel = new(14_007);
    public static readonly NotificationErrorCodes NoChannel = new(14_008);
    public static readonly NotificationErrorCodes DeliveryFailed = new(14_009);
    public static readonly NotificationErrorCodes ActionNotAllowed = new(14_010);
}

public record NotificationErrors
{
    public static ErrorModel TypeNotFound() => new(NotificationErrorCodes.TypeNotFound, "Notification type not found.");
    public static ErrorModel Validation() => new(NotificationErrorCodes.Validation, "Notification validation failed.");
    public static ErrorModel TemplateNotFound() => new(NotificationErrorCodes.TemplateNotFound, "Notification template not found.");
    public static ErrorModel SelectionRuleNotFound() => new(NotificationErrorCodes.SelectionRuleNotFound, "Template selection rule not found.");
    public static ErrorModel DuplicateKey() => new(NotificationErrorCodes.DuplicateKey, "A notification type with this key already exists.");
    public static ErrorModel DuplicateTemplate() => new(NotificationErrorCodes.DuplicateTemplate, "A template with this channel, language and variant already exists.");
    public static ErrorModel NotificationNotFound() => new(NotificationErrorCodes.NotificationNotFound, "Notification not found.");
    public static ErrorModel InvalidChannel() => new(NotificationErrorCodes.InvalidChannel, "Unknown notification channel.");
    public static ErrorModel NoChannel() => new(NotificationErrorCodes.NoChannel, "None of the requested channels is enabled for this notification type.");
    public static ErrorModel DeliveryFailed() => new(NotificationErrorCodes.DeliveryFailed, "At least one channel failed to deliver; it can be retried.");
    public static ErrorModel ActionNotAllowed() => new(NotificationErrorCodes.ActionNotAllowed, "You do not have permission to do this action.");
}
