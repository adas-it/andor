namespace Andor.Communications.Contracts.Requests;

public record CreateNotificationTypeInput(
    string Key,
    string Name,
    int Category,
    List<string> Channels);

public record UpdateNotificationTypeInput(
    string Name,
    int Category,
    List<string> Channels);

public record NotificationTemplateInput(
    string Channel,
    string Variant,
    string ContentLanguage,
    string? Subject,
    string Body,
    bool IsDefault);

public record UpdateNotificationTemplateInput(
    string? Subject,
    string Body,
    bool IsDefault);

public record TemplateSelectionRuleInput(
    string Name,
    string Variant,
    string? Channel,
    int StartMonth,
    int StartDay,
    int EndMonth,
    int EndDay,
    int Priority,
    bool Enabled);
