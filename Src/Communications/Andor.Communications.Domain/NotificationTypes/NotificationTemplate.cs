using Andor.Communications.Domain.Errors;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.NotificationTypes;

/// <summary>
/// The content used to render one notification type on one channel for one language. Several
/// variants can coexist (e.g. "default", "halloween", "carnival"); a
/// <see cref="TemplateSelectionRule"/> decides when a non-default variant is used.
/// </summary>
public class NotificationTemplate : Entity<NotificationTemplateId>
{
    public const string DefaultVariant = "default";
    public const int VariantMaxLength = 50;
    public const int SubjectMaxLength = 200;
    public const int ContentLanguageMaxLength = 10;
    public const int PreviewTextMaxLength = 300;

    public NotificationTypeId NotificationTypeId { get; private set; }
    public NotificationType? NotificationType { get; private set; }
    public NotificationChannel Channel { get; private set; }
    public string Variant { get; private set; }
    public string ContentLanguage { get; private set; }
    public string Subject { get; private set; }
    public string Body { get; private set; }

    /// <summary>Inbox preview line (email only); shown by most mail clients after the subject.</summary>
    public string? PreviewText { get; private set; }
    public bool IsDefault { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private NotificationTemplate()
    {
        Channel = NotificationChannel.Undefined;
        Variant = string.Empty;
        ContentLanguage = string.Empty;
        Subject = string.Empty;
        Body = string.Empty;
    }

    private NotificationTemplate(
        NotificationTemplateId id,
        NotificationTypeId notificationTypeId,
        NotificationChannel channel,
        string variant,
        string contentLanguage,
        string subject,
        string body,
        bool isDefault,
        DateTime createdAt)
    {
        Id = id;
        NotificationTypeId = notificationTypeId;
        Channel = channel;
        Variant = variant;
        ContentLanguage = contentLanguage;
        Subject = subject;
        Body = body;
        IsDefault = isDefault;
        CreatedAt = createdAt;
    }

    public static (DomainResult, NotificationTemplate?) New(
        NotificationTypeId notificationTypeId,
        NotificationChannel channel,
        string variant,
        string contentLanguage,
        string subject,
        string body,
        bool isDefault,
        string? previewText = null)
    {
        var entity = new NotificationTemplate(
            NotificationTemplateId.New(),
            notificationTypeId,
            channel,
            NormalizeVariant(variant),
            (contentLanguage ?? string.Empty).Trim(),
            subject ?? string.Empty,
            body ?? string.Empty,
            isDefault,
            DateTime.UtcNow);

        entity.PreviewText = NormalizePreview(previewText);

        var errors = entity.Check();

        return errors.Count != 0
            ? (DomainResult.Failure(errors: errors), null)
            : (DomainResult.Success(), entity);
    }

    internal DomainResult Change(string subject, string body) => Change(subject, body, PreviewText);

    internal DomainResult Change(string subject, string body, string? previewText)
    {
        var previous = (Subject, Body, PreviewText);
        Subject = subject ?? string.Empty;
        Body = body ?? string.Empty;
        PreviewText = NormalizePreview(previewText);

        var errors = Check();
        if (errors.Count != 0)
        {
            (Subject, Body, PreviewText) = previous;
            return DomainResult.Failure(errors: errors);
        }

        return DomainResult.Success();
    }

    internal void SetDefault(bool isDefault) => IsDefault = isDefault;

    public bool Matches(NotificationChannel channel, string contentLanguage)
        => Channel == channel
           && string.Equals(ContentLanguage, contentLanguage, StringComparison.OrdinalIgnoreCase);

    private static string? NormalizePreview(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static string NormalizeVariant(string? variant)
        => string.IsNullOrWhiteSpace(variant) ? DefaultVariant : variant.Trim().ToLowerInvariant();

    private List<Notification> Check()
    {
        var errors = new List<Notification>();

        void Add(Notification? n)
        {
            if (n is not null)
            {
                errors.Add(n);
            }
        }

        Add(Variant.NotNullOrEmptyOrWhiteSpace());
        Add(Variant.BetweenLength(2, VariantMaxLength));
        Add(ContentLanguage.NotNullOrEmptyOrWhiteSpace());
        Add(ContentLanguage.BetweenLength(2, ContentLanguageMaxLength));
        Add(Body.NotNullOrEmptyOrWhiteSpace());

        if (Subject.Length > SubjectMaxLength)
        {
            errors.Add(new Notification(nameof(Subject),
                $"Subject must have at most {SubjectMaxLength} characters.",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        if (PreviewText is { Length: > PreviewTextMaxLength })
        {
            errors.Add(new Notification(nameof(PreviewText),
                $"Preview text must have at most {PreviewTextMaxLength} characters.",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        if (!NotificationChannel.Supported.Contains(Channel))
        {
            errors.Add(new Notification(nameof(Channel), "Channel is not supported.",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        return errors;
    }
}
