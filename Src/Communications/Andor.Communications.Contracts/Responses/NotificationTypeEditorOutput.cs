namespace Andor.Communications.Contracts.Responses;

/// <summary>One template (channel + language + variant) of the editor's working copy.</summary>
public record TemplateDraftEntryDto(
    string Channel,
    string Language,
    string Variant,
    string Subject,
    string? PreviewText,
    string Body,
    bool Enabled);

/// <summary>
/// What the admin editor shows: the working copy (draft when there is one, otherwise what is published)
/// plus the publication state used for "Publish vN" and "Last changed by".
/// </summary>
public record NotificationTypeEditorOutput(
    Guid Id,
    string Key,
    string Name,
    KeyValuePair<int, string> Category,
    int PublishedVersion,
    DateTime? PublishedAt,
    bool HasDraft,
    string? LastChangedBy,
    DateTime? LastChangedAt,
    IReadOnlyList<TemplateDraftEntryDto> Entries,
    IReadOnlyList<string> Channels)
{
    /// <summary>The version a publish would create.</summary>
    public int NextVersion => PublishedVersion + 1;
}

public record TestSendOutput(Guid NotificationId, string Status, IReadOnlyList<NotificationDeliveryOutput> Deliveries);
