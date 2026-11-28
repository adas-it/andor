using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Moq;

namespace Andor.Communications.Domain.Tests.NotificationTypes;

internal static class NotificationTypeFixture
{
    /// <summary>Runs <see cref="NotificationType.NewAsync"/> through a validator (passing by default) and returns its outcome.</summary>
    public static Task<(DomainResult, NotificationType?)> CreateAsync(
        INotificationTypeValidator? validator = null,
        string key = "budget_limit_reached",
        string name = "Budget limit reached",
        NotificationChannel[]? channels = null,
        Guid? userId = null)
        => NotificationType.NewAsync(
            NotificationTypeId.New(),
            key,
            name,
            NotificationCategory.Information,
            channels is null || channels.Length == 0 ? [NotificationChannel.Email, NotificationChannel.InApp] : channels,
            skipValidations: false,
            userId ?? Guid.NewGuid(),
            validator ?? CreateValidator(),
            CancellationToken.None);

    /// <summary>A validator that reports the given notifications (none = valid).</summary>
    public static INotificationTypeValidator CreateValidator(IEnumerable<Notification>? notifications = null)
    {
        var validator = new Mock<INotificationTypeValidator>();
        validator
            .Setup(v => v.ValidateCreationAsync(It.IsAny<NotificationType>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => notifications?.ToList() ?? []);
        return validator.Object;
    }

    /// <summary>A valid, unpublished type with the given channels (Email and InApp by default).</summary>
    public static async Task<NotificationType> CreateValidAsync(params NotificationChannel[] channels)
    {
        var (result, type) = await CreateAsync(channels: channels);

        Assert.True(result.IsSuccess);
        return type!;
    }

    /// <summary>A published type with an English default email template.</summary>
    public static async Task<NotificationType> CreatePublishedAsync()
    {
        var type = await CreateValidAsync();
        var (result, _) = type.AddTemplate(NotificationChannel.Email, "default", "en", "Over budget", "Hello {{user.firstName}}", true);
        Assert.True(result.IsSuccess);
        return type;
    }

    public static TemplateDraftEntry Entry(string channel = "email", string language = "en", string subject = "Over budget",
        string body = "Hello {{user.firstName}}", bool enabled = true, string? preview = null)
        => new(channel, language, "default", subject, preview, body, enabled);
}
