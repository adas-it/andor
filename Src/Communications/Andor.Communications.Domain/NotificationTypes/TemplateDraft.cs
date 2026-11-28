namespace Andor.Communications.Domain.NotificationTypes;

/// <summary>
/// One template of the working copy shown in the admin editor: the content of a notification type
/// on one channel, language and variant. <see cref="Enabled"/> false means "do not send on this
/// channel in this language"; on publish the matching template is removed (or never created).
/// </summary>
public sealed record TemplateDraftEntry(
    string Channel,
    string Language,
    string Variant,
    string Subject,
    string? PreviewText,
    string Body,
    bool Enabled);

/// <summary>The unpublished working copy of a notification type's name and templates.</summary>
public sealed record TemplateDraft(string Name, IReadOnlyList<TemplateDraftEntry> Entries);
