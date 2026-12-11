using Andor.Communications.Domain.Events;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.Tests.NotificationTypes;

public class NotificationTypeNewAsyncTests
{
    [Fact]
    public async Task NewAsync_WithValidData_NormalizesKeyAndKeepsChannels()
    {
        var userId = Guid.NewGuid();

        var (result, type) = await NotificationTypeFixture.CreateAsync(
            key: "  Resource_Deleted ", channels: [NotificationChannel.Email, NotificationChannel.InApp], userId: userId);

        Assert.True(result.IsSuccess);
        Assert.Equal("resource_deleted", type!.Key);
        Assert.Equal("email,in_app", type.EnabledChannels);
        Assert.Equal([NotificationChannel.Email, NotificationChannel.InApp], type.GetChannels());
        var created = Assert.IsType<NotificationTypeCreated>(Assert.Single(type.Events));
        Assert.Equal(userId, created.UserId);
    }

    [Theory]
    [InlineData("chat.mention")]
    [InlineData("chat.topic_opened")]
    [InlineData("movement-edit-reverted")]
    [InlineData("resource_deleted")]
    public async Task NewAsync_AcceptsTheKeysTheModulesSend(string key)
    {
        var (result, _) = await NotificationType.NewAsync(NotificationTypeId.New(), key, "Welcome",
            NotificationCategory.Information, [NotificationChannel.Email], false, Guid.NewGuid(),
            new NotificationTypeValidator(), CancellationToken.None);

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData("Has Space")]
    [InlineData("hífen-key")]
    [InlineData("_leading")]
    [InlineData("trailing.")]
    [InlineData("double..dot")]
    [InlineData("dot-.dash")]
    public async Task NewAsync_WithInvalidKey_FailsWithTheRealValidator(string key)
    {
        var (result, type) = await NotificationType.NewAsync(NotificationTypeId.New(), key, "Welcome",
            NotificationCategory.Information, [NotificationChannel.Email], false, Guid.NewGuid(),
            new NotificationTypeValidator(), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Empty(type!.Events);
    }

    [Fact]
    public async Task NewAsync_WhenValidatorReportsErrors_FailsWithoutEvent()
    {
        var validator = NotificationTypeFixture.CreateValidator(
            [new Notification("Key", "duplicated", CommonErrorCodes.Validation)]);

        var (result, type) = await NotificationTypeFixture.CreateAsync(validator);

        Assert.True(result.IsFailure);
        Assert.Empty(type!.Events);
    }

    [Fact]
    public async Task AddTemplate_FirstTemplateOfChannelBecomesDefault_AndDuplicateVariantIsRejected()
    {
        var type = await NotificationTypeFixture.CreateValidAsync();

        var (first, template) = type.AddTemplate(NotificationChannel.Email, "halloween", "en", "Boo", "Body", isDefault: false);
        var (duplicate, _) = type.AddTemplate(NotificationChannel.Email, "Halloween", "en", "Boo", "Body", isDefault: false);

        Assert.True(first.IsSuccess);
        Assert.True(template!.IsDefault);
        Assert.True(duplicate.IsFailure);
    }

    [Fact]
    public async Task AddTemplate_NewDefaultReplacesThePreviousDefaultOfSameChannelAndLanguage()
    {
        var type = await NotificationTypeFixture.CreateValidAsync(NotificationChannel.Email, NotificationChannel.InApp);
        var (_, original) = type.AddTemplate(NotificationChannel.Email, "default", "en", "Hi", "Body", true);
        var (_, inApp) = type.AddTemplate(NotificationChannel.InApp, "default", "en", "Hi", "Body", true);

        var (_, replacement) = type.AddTemplate(NotificationChannel.Email, "v2", "en", "Hi", "Body", true);

        Assert.False(original!.IsDefault);
        Assert.True(replacement!.IsDefault);
        Assert.True(inApp!.IsDefault);
    }
}
