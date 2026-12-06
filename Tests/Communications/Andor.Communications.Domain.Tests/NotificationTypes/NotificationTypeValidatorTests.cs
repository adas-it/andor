using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.NotificationTypes;

public class NotificationTypeValidatorTests
{
    private static async Task<NotificationType> TypeAsync(string key, NotificationChannel[] channels)
    {
        var (_, type) = await NotificationType.NewAsync(NotificationTypeId.New(), key, "Welcome",
            NotificationCategory.Information, channels, skipValidations: true, Guid.NewGuid(),
            NotificationTypeFixture.CreateValidator(), TestContext.Current.CancellationToken);
        return type!;
    }

    [Fact]
    public async Task ValidateCreation_OfAValidType_ReportsNothing()
    {
        var type = await TypeAsync("welcome", [NotificationChannel.Email]);

        var notifications = await new NotificationTypeValidator().ValidateCreationAsync(type, TestContext.Current.CancellationToken);

        Assert.Empty(notifications);
    }

    [Fact]
    public async Task ValidateCreation_WithAnUnknownRawChannel_ReportsTheChannel()
    {
        var type = await TypeAsync("welcome", [NotificationChannel.Email]);
        typeof(NotificationType).GetProperty(nameof(NotificationType.EnabledChannels))!.SetValue(type, "email,fax");

        var notifications = await new NotificationTypeValidator().ValidateCreationAsync(type, TestContext.Current.CancellationToken);

        Assert.Contains(notifications, n => n.FieldName == nameof(NotificationType.EnabledChannels));
    }

    [Fact]
    public async Task ValidateCreation_WithTooLongKey_ReportsTheKey()
    {
        var type = await TypeAsync(new string('a', NotificationType.KeyMaxLength + 1), [NotificationChannel.Email]);

        var notifications = await new NotificationTypeValidator().ValidateCreationAsync(type, TestContext.Current.CancellationToken);

        Assert.Contains(notifications, n => n.FieldName == nameof(NotificationType.Key));
    }
}
