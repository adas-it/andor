using Andor.Communications.Domain.Errors;
using Andor.Communications.Domain.Events;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;
using System.Text.RegularExpressions;

namespace Andor.Communications.Domain.NotificationTypes;

/// <summary>
/// A kind of notice the platform can send, such as <c>welcome</c> or <c>resource_deleted</c>.
/// It owns the channels it is delivered through, the content (templates) per channel and the
/// selection rules that pick seasonal variants. Formerly called "Rule" (the "régua de comunicação").
/// </summary>
public partial class NotificationType : AggregateRoot<NotificationTypeId>
{
    public const int KeyMaxLength = 64;
    public const int NameMaxLength = 70;

    public string Key { get; private set; }
    public string Name { get; private set; }
    public NotificationCategory Category { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    /// <summary>Comma separated channel names, persisted as-is (e.g. "email,in_app").</summary>
    public string EnabledChannels { get; private set; }

    public ICollection<NotificationTemplate> Templates { get; private set; }
    public ICollection<TemplateSelectionRule> SelectionRules { get; private set; }

    public IReadOnlyList<NotificationChannel> GetChannels()
        => EnabledChannels
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NotificationChannel.FromName)
            .Where(c => c is not null)
            .Select(c => c!)
            .Distinct()
            .ToList();

    private NotificationType()
    {
        Key = string.Empty;
        Name = string.Empty;
        Category = NotificationCategory.Undefined;
        EnabledChannels = string.Empty;
        Templates = [];
        SelectionRules = [];
    }

    private NotificationType(
        NotificationTypeId id,
        string key,
        string name,
        NotificationCategory category,
        IEnumerable<NotificationChannel> channels,
        DateTime createdAt)
    {
        Id = id;
        Key = key;
        Name = name;
        Category = category;
        EnabledChannels = JoinChannels(channels);
        CreatedAt = createdAt;
        Templates = [];
        SelectionRules = [];
    }

    public static async Task<(DomainResult, NotificationType?)> NewAsync(
        NotificationTypeId id,
        string key,
        string name,
        NotificationCategory category,
        IEnumerable<NotificationChannel> channels,
        bool skipValidations,
        Guid userId,
        INotificationTypeValidator validator,
        CancellationToken cancellationToken)
    {
        var entity = new NotificationType(
            id,
            NormalizeKey(key),
            (name ?? string.Empty).Trim(),
            category,
            channels,
            DateTime.UtcNow);

        DomainResult result;
        if (skipValidations)
        {
            result = DomainResult.Success(infos:
            [
                new Notification("", "All Validations has been skipped.", CommunicationsErrorCodes.SkippedValidations)
            ]);
        }
        else
        {
            result = await entity.ValidateAsync(validator, cancellationToken);
        }

        if (result.IsSuccess)
        {
            entity.RaiseDomainEvent(NotificationTypeCreated.From(entity, userId));
        }

        return (result, entity);
    }

    public DomainResult Update(string name, NotificationCategory category, IEnumerable<NotificationChannel> channels)
    {
        var errors = ValidateCore((name ?? string.Empty).Trim(), Key, category, channels.ToList());
        if (errors.Count != 0)
        {
            return DomainResult.Failure(errors: errors);
        }

        Name = name!.Trim();
        Category = category;
        EnabledChannels = JoinChannels(channels);
        Touch();
        return DomainResult.Success();
    }

    public (DomainResult, NotificationTemplate?) AddTemplate(
        NotificationChannel channel,
        string variant,
        string contentLanguage,
        string subject,
        string body,
        bool isDefault)
    {
        var (result, template) = NotificationTemplate.New(Id, channel, variant, contentLanguage, subject, body, isDefault);
        if (result.IsFailure || template is null)
        {
            return (result, null);
        }

        if (Templates.Any(t => t.Matches(channel, template.ContentLanguage)
                               && string.Equals(t.Variant, template.Variant, StringComparison.OrdinalIgnoreCase)))
        {
            return (Failure(nameof(NotificationTemplate.Variant),
                $"A '{template.Variant}' template already exists for {channel.Name}/{template.ContentLanguage}.",
                CommunicationsErrorCodes.DuplicateTemplate), null);
        }

        // The first template of a channel/language becomes its default so resolution always finds content.
        var becomesDefault = isDefault || !Templates.Any(t => t.Matches(channel, template.ContentLanguage) && t.IsDefault);
        if (becomesDefault)
        {
            UnsetDefaults(channel, template.ContentLanguage);
        }

        template.SetDefault(becomesDefault);
        Templates.Add(template);
        MarkPublishedIfFirst();
        Touch();
        return (DomainResult.Success(), template);
    }

    public DomainResult UpdateTemplate(NotificationTemplateId templateId, string subject, string body, bool isDefault)
    {
        var template = Templates.FirstOrDefault(t => t.Id == templateId);
        if (template is null)
        {
            return Failure(nameof(templateId), "Template not found.", CommunicationsErrorCodes.TemplateNotFound);
        }

        var result = template.Change(subject, body);
        if (result.IsFailure)
        {
            return result;
        }

        if (isDefault && !template.IsDefault)
        {
            UnsetDefaults(template.Channel, template.ContentLanguage);
            template.SetDefault(true);
        }

        Touch();
        return DomainResult.Success();
    }

    public DomainResult RemoveTemplate(NotificationTemplateId templateId)
    {
        var template = Templates.FirstOrDefault(t => t.Id == templateId);
        if (template is null)
        {
            return Failure(nameof(templateId), "Template not found.", CommunicationsErrorCodes.TemplateNotFound);
        }

        Templates.Remove(template);

        if (template.IsDefault)
        {
            var replacement = Templates
                .Where(t => t.Matches(template.Channel, template.ContentLanguage))
                .OrderBy(t => t.Variant == NotificationTemplate.DefaultVariant ? 0 : 1)
                .ThenBy(t => t.CreatedAt)
                .FirstOrDefault();
            replacement?.SetDefault(true);
        }

        Touch();
        return DomainResult.Success();
    }

    public (DomainResult, TemplateSelectionRule?) AddSelectionRule(
        string name,
        string variant,
        NotificationChannel? channel,
        int startMonth,
        int startDay,
        int endMonth,
        int endDay,
        int priority,
        bool enabled)
    {
        var (result, rule) = TemplateSelectionRule.New(Id, name, variant, channel, startMonth, startDay, endMonth, endDay, priority, enabled);
        if (result.IsFailure || rule is null)
        {
            return (result, null);
        }

        SelectionRules.Add(rule);
        Touch();
        return (result, rule);
    }

    public DomainResult UpdateSelectionRule(
        TemplateSelectionRuleId ruleId,
        string name,
        string variant,
        NotificationChannel? channel,
        int startMonth,
        int startDay,
        int endMonth,
        int endDay,
        int priority,
        bool enabled)
    {
        var rule = SelectionRules.FirstOrDefault(r => r.Id == ruleId);
        if (rule is null)
        {
            return Failure(nameof(ruleId), "Selection rule not found.", CommunicationsErrorCodes.SelectionRuleNotFound);
        }

        var result = rule.Change(name, variant, channel, startMonth, startDay, endMonth, endDay, priority, enabled);
        if (result.IsSuccess)
        {
            Touch();
        }

        return result;
    }

    public DomainResult RemoveSelectionRule(TemplateSelectionRuleId ruleId)
    {
        var rule = SelectionRules.FirstOrDefault(r => r.Id == ruleId);
        if (rule is null)
        {
            return Failure(nameof(ruleId), "Selection rule not found.", CommunicationsErrorCodes.SelectionRuleNotFound);
        }

        SelectionRules.Remove(rule);
        Touch();
        return DomainResult.Success();
    }

    /// <summary>
    /// Picks the template for a channel and language. Order: an explicitly requested variant, then the
    /// highest-priority active selection rule whose variant exists, then the default template.
    /// Returns null when no template exists for the channel/language.
    /// </summary>
    public TemplateResolution? ResolveTemplate(
        NotificationChannel channel,
        string contentLanguage,
        string? requestedVariant,
        DateTime utcNow)
    {
        var candidates = Templates.Where(t => t.Matches(channel, contentLanguage)).ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(requestedVariant))
        {
            var requested = NotificationTemplate.NormalizeVariant(requestedVariant);
            var explicitTemplate = candidates.FirstOrDefault(t => t.Variant == requested);
            if (explicitTemplate is not null)
            {
                return new TemplateResolution(explicitTemplate, TemplateResolutionSource.RequestedVariant, null);
            }
        }

        foreach (var rule in SelectionRules
                     .Where(r => r.AppliesTo(channel, utcNow))
                     .OrderByDescending(r => r.Priority)
                     .ThenBy(r => r.CreatedAt))
        {
            var seasonal = candidates.FirstOrDefault(t => t.Variant == rule.Variant);
            if (seasonal is not null)
            {
                return new TemplateResolution(seasonal, TemplateResolutionSource.SelectionRule, rule);
            }
        }

        var fallback = candidates.FirstOrDefault(t => t.IsDefault)
                       ?? candidates.FirstOrDefault(t => t.Variant == NotificationTemplate.DefaultVariant);

        return fallback is null ? null : new TemplateResolution(fallback, TemplateResolutionSource.Default, null);
    }

    public bool IsChannelEnabled(NotificationChannel channel) => GetChannels().Contains(channel);

    public static string NormalizeKey(string? key)
        => (key ?? string.Empty).Trim().ToLowerInvariant();

    internal List<Notification> ValidateCore(
        string name,
        string key,
        NotificationCategory category,
        IReadOnlyCollection<NotificationChannel> channels)
    {
        var errors = new List<Notification>();

        void Add(Notification? n)
        {
            if (n is not null)
            {
                errors.Add(n);
            }
        }

        Add(name.NotNullOrEmptyOrWhiteSpace(nameof(Name)));
        Add(name.BetweenLength(2, NameMaxLength, nameof(Name)));
        Add(key.NotNullOrEmptyOrWhiteSpace(nameof(Key)));

        if (!KeyPattern().IsMatch(key) || key.Length > KeyMaxLength)
        {
            errors.Add(new Notification(nameof(Key),
                $"Key must be lower case words (a-z, 0-9) joined by \"_\", \".\" or \"-\", with at most {KeyMaxLength} characters.",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        if (category == NotificationCategory.Undefined)
        {
            errors.Add(new Notification(nameof(Category), "Category is required.",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        if (channels.Any(c => !NotificationChannel.Supported.Contains(c)))
        {
            errors.Add(new Notification(nameof(EnabledChannels), "Channel is not supported.",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        return errors;
    }

    private void UnsetDefaults(NotificationChannel channel, string contentLanguage)
    {
        foreach (var other in Templates.Where(t => t.Matches(channel, contentLanguage)))
        {
            other.SetDefault(false);
        }
    }

    private void Touch() => UpdatedAt = DateTime.UtcNow;

    private static DomainResult Failure(string field, string message, Andor.Domain.Common.ValuesObjects.DomainErrorCode code)
        => DomainResult.Failure(errors: [new Notification(field, message, code)]);

    private static string JoinChannels(IEnumerable<NotificationChannel> channels)
        => string.Join(',', channels.Where(c => c is not null).Select(c => c.Name).Distinct());

    // lower case words joined by "_", "." or "-": the modules send keys such as "chat.mention" and "movement-edit-reverted"
    [GeneratedRegex("^[a-z0-9]+(?:[._-][a-z0-9]+)*$")]
    private static partial Regex KeyPattern();
}

public enum TemplateResolutionSource
{
    RequestedVariant,
    SelectionRule,
    Default,
}

public sealed record TemplateResolution(
    NotificationTemplate Template,
    TemplateResolutionSource Source,
    TemplateSelectionRule? Rule);
