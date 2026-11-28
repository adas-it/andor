namespace Andor.Communications.Contracts.Responses;

public record NotificationChannelOutput(int Key, string Name);

public record NotificationTypeSummaryOutput(
    Guid Id,
    string Key,
    string Name,
    KeyValuePair<int, string> Category,
    IReadOnlyList<string> Channels,
    int TemplateCount,
    int SelectionRuleCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int PublishedVersion = 0,
    bool HasDraft = false,
    DateTime? PublishedAt = null,
    string? LastChangedBy = null,
    DateTime? LastChangedAt = null,
    IReadOnlyList<string>? Languages = null,
    IReadOnlyList<string>? DraftChannels = null);

public record NotificationTypeOutput(
    Guid Id,
    string Key,
    string Name,
    KeyValuePair<int, string> Category,
    IReadOnlyList<string> Channels,
    IReadOnlyList<NotificationTemplateOutput> Templates,
    IReadOnlyList<TemplateSelectionRuleOutput> SelectionRules,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int PublishedVersion = 0,
    bool HasDraft = false);

public record NotificationTemplateOutput(
    Guid Id,
    string Channel,
    string Variant,
    string ContentLanguage,
    string Subject,
    string Body,
    bool IsDefault,
    DateTime CreatedAt,
    string? PreviewText = null);

public record TemplateSelectionRuleOutput(
    Guid Id,
    string Name,
    string Variant,
    string? Channel,
    int StartMonth,
    int StartDay,
    int EndMonth,
    int EndDay,
    int Priority,
    bool Enabled,
    bool ActiveNow);
