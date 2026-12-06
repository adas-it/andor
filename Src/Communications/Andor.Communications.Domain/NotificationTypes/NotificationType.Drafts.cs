using System.Text.Json;
using Andor.Communications.Domain.Errors;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.NotificationTypes;

/// <summary>
/// Draft / publish workflow for the admin console: edits are kept as a draft until published, and
/// delivery keeps using the published templates meanwhile. Publishing applies the draft to the
/// templates and bumps <see cref="PublishedVersion"/>.
/// </summary>
public partial class NotificationType
{
    public const int ChangedByMaxLength = 100;

    private static readonly JsonSerializerOptions DraftJsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>0 while the type was never published; incremented on every publish.</summary>
    public int PublishedVersion { get; private set; }

    public DateTime? PublishedAt { get; private set; }

    /// <summary>Serialized <see cref="TemplateDraft"/>; null when there are no unpublished changes.</summary>
    public string? DraftJson { get; private set; }

    public string? LastChangedBy { get; private set; }

    public DateTime? LastChangedAt { get; private set; }

    public bool HasDraft => !string.IsNullOrEmpty(DraftJson);

    /// <summary>The draft when there is one, otherwise a snapshot of what is published.</summary>
    public TemplateDraft WorkingCopy()
    {
        if (HasDraft)
        {
            var draft = JsonSerializer.Deserialize<TemplateDraft>(DraftJson!, DraftJsonOptions);
            if (draft is not null)
            {
                return draft;
            }
        }

        return PublishedSnapshot();
    }

    public TemplateDraft PublishedSnapshot()
        => new(Name,
            Templates
                .OrderBy(t => t.Channel.Key)
                .ThenBy(t => t.ContentLanguage, StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.Variant, StringComparer.Ordinal)
                .Select(t => new TemplateDraftEntry(t.Channel.Name, t.ContentLanguage, t.Variant, t.Subject,
                    t.PreviewText, t.Body, true))
                .ToList());

    public DomainResult SaveDraft(TemplateDraft draft, string? changedBy, DateTime utcNow)
    {
        var (normalized, errors) = Normalize(draft);
        if (errors.Count != 0)
        {
            return DomainResult.Failure(errors: errors);
        }

        // A draft that equals what is published is not a change: drop it.
        DraftJson = SameAsPublished(normalized)
            ? null
            : JsonSerializer.Serialize(normalized, DraftJsonOptions);

        RecordChange(changedBy, utcNow);
        return DomainResult.Success();
    }

    public DomainResult DiscardDraft(string? changedBy, DateTime utcNow)
    {
        if (!HasDraft)
        {
            return DomainResult.Success();
        }

        DraftJson = null;
        RecordChange(changedBy, utcNow);
        return DomainResult.Success();
    }

    public DomainResult Publish(string? changedBy, DateTime utcNow)
    {
        if (!HasDraft)
        {
            return DomainResult.Failure(errors:
            [
                new Andor.Foundation.Domain.ValuesObjects.Notification(nameof(DraftJson), "There are no changes to publish.",
                    CommunicationsErrorCodes.NotificationTypeValidation)
            ]);
        }

        var (draft, errors) = Normalize(WorkingCopy());
        if (errors.Count != 0)
        {
            return DomainResult.Failure(errors: errors);
        }

        var previousVersion = PublishedVersion;

        foreach (var entry in draft.Entries)
        {
            var channel = NotificationChannel.FromName(entry.Channel)!;
            var existing = Templates.FirstOrDefault(t => t.Matches(channel, entry.Language)
                                                         && string.Equals(t.Variant, entry.Variant, StringComparison.OrdinalIgnoreCase));

            if (!entry.Enabled)
            {
                if (existing is not null)
                {
                    var removed = RemoveTemplate(existing.Id);
                    if (removed.IsFailure)
                    {
                        return removed;
                    }
                }

                continue;
            }

            if (existing is null)
            {
                var (added, template) = AddTemplate(channel, entry.Variant, entry.Language, entry.Subject, entry.Body, false);
                if (added.IsFailure || template is null)
                {
                    return added;
                }

                var preview = template.Change(entry.Subject, entry.Body, entry.PreviewText);
                if (preview.IsFailure)
                {
                    return preview;
                }
            }
            else
            {
                var changed = existing.Change(entry.Subject, entry.Body, entry.PreviewText);
                if (changed.IsFailure)
                {
                    return changed;
                }
            }
        }

        var renamed = Update(draft.Name, Category, ChannelsAfterPublish());
        if (renamed.IsFailure)
        {
            return renamed;
        }

        DraftJson = null;
        PublishedVersion = previousVersion + 1;
        PublishedAt = utcNow;
        RecordChange(changedBy, utcNow);
        return DomainResult.Success();
    }

    private void MarkPublishedIfFirst()
    {
        // Templates added directly (not through the draft workflow) are live immediately.
        if (PublishedVersion == 0)
        {
            PublishedVersion = 1;
            PublishedAt = DateTime.UtcNow;
        }
    }

    private IReadOnlyList<NotificationChannel> ChannelsAfterPublish()
    {
        var withContent = Templates.Select(t => t.Channel).Distinct().OrderBy(c => c.Key).ToList();
        return withContent.Count == 0 ? GetChannels() : withContent;
    }

    private void RecordChange(string? changedBy, DateTime utcNow)
    {
        LastChangedBy = string.IsNullOrWhiteSpace(changedBy)
            ? null
            : changedBy.Trim()[..Math.Min(changedBy.Trim().Length, ChangedByMaxLength)];
        LastChangedAt = utcNow;
    }

    private bool SameAsPublished(TemplateDraft draft)
    {
        var published = PublishedSnapshot();
        if (!string.Equals(draft.Name, published.Name, StringComparison.Ordinal))
        {
            return false;
        }

        static string Key(TemplateDraftEntry e)
            => JsonSerializer.Serialize(e with { Channel = e.Channel.ToLowerInvariant(), Language = e.Language.ToLowerInvariant() });

        var left = draft.Entries.Where(e => e.Enabled).Select(Key).Order(StringComparer.Ordinal);
        var right = published.Entries.Select(Key).Order(StringComparer.Ordinal);
        return left.SequenceEqual(right, StringComparer.Ordinal);
    }

    private (TemplateDraft Draft, List<Andor.Foundation.Domain.ValuesObjects.Notification> Errors) Normalize(TemplateDraft draft)
    {
        var errors = new List<Andor.Foundation.Domain.ValuesObjects.Notification>();
        var name = (draft.Name ?? string.Empty).Trim();

        if (name.Length < 2 || name.Length > NameMaxLength)
        {
            errors.Add(new Andor.Foundation.Domain.ValuesObjects.Notification(nameof(Name),
                $"Name must have between 2 and {NameMaxLength} characters.", CommunicationsErrorCodes.NotificationTypeValidation));
        }

        var entries = new List<TemplateDraftEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in draft.Entries ?? [])
        {
            var channel = NotificationChannel.FromName(raw.Channel);
            var language = (raw.Language ?? string.Empty).Trim();
            var variant = NotificationTemplate.NormalizeVariant(raw.Variant);
            var subject = raw.Subject ?? string.Empty;
            var body = raw.Body ?? string.Empty;
            var preview = string.IsNullOrWhiteSpace(raw.PreviewText) ? null : raw.PreviewText.Trim();

            void Fail(string field, string message)
                => errors.Add(new Andor.Foundation.Domain.ValuesObjects.Notification(field, message,
                    CommunicationsErrorCodes.NotificationTypeValidation));

            if (channel is null || !NotificationChannel.Supported.Contains(channel))
            {
                Fail(nameof(TemplateDraftEntry.Channel), $"Unknown channel '{raw.Channel}'.");
                continue;
            }

            if (language.Length < 2 || language.Length > NotificationTemplate.ContentLanguageMaxLength)
            {
                Fail(nameof(TemplateDraftEntry.Language), "Language must have between 2 and 10 characters.");
            }

            if (!seen.Add($"{channel.Name}|{language}|{variant}"))
            {
                Fail(nameof(TemplateDraftEntry.Variant),
                    $"Duplicate template for {channel.Name}/{language}/{variant}.");
            }

            if (subject.Length > NotificationTemplate.SubjectMaxLength)
            {
                Fail(nameof(TemplateDraftEntry.Subject),
                    $"Subject must have at most {NotificationTemplate.SubjectMaxLength} characters.");
            }

            if (preview is { Length: > NotificationTemplate.PreviewTextMaxLength })
            {
                Fail(nameof(TemplateDraftEntry.PreviewText),
                    $"Preview text must have at most {NotificationTemplate.PreviewTextMaxLength} characters.");
            }

            if (raw.Enabled && string.IsNullOrWhiteSpace(body))
            {
                Fail(nameof(TemplateDraftEntry.Body), $"The {channel.Name} body in {language} cannot be empty.");
            }

            entries.Add(new TemplateDraftEntry(channel.Name, language, variant, subject, preview, body, raw.Enabled));
        }

        var ordered = entries
            .OrderBy(e => NotificationChannel.FromName(e.Channel)!.Key)
            .ThenBy(e => e.Language, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Variant, StringComparer.Ordinal)
            .ToList();

        return (new TemplateDraft(name, ordered), errors);
    }
}
