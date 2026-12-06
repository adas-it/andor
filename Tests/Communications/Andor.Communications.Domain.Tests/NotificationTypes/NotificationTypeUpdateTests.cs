using Andor.Communications.Domain.Errors;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.Tests.NotificationTypes;

public class NotificationTypeUpdateTests
{
    [Fact]
    public async Task NewAsync_WithSkippedValidations_SucceedsWithAnInfoAndRaisesTheEvent()
    {
        var (result, type) = await NotificationType.NewAsync(NotificationTypeId.New(), "welcome", "Welcome",
            NotificationCategory.Information, [NotificationChannel.Email], skipValidations: true, Guid.NewGuid(),
            NotificationTypeFixture.CreateValidator([new Notification("Key", "ignored", CommunicationsErrorCodes.DuplicateKey)]),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Contains(result.Infos, i => i.Error == CommunicationsErrorCodes.SkippedValidations);
        Assert.Single(type!.Events);
    }

    [Fact]
    public async Task Update_ChangesNameCategoryAndChannels()
    {
        var type = await NotificationTypeFixture.CreateValidAsync();

        var result = type.Update("  Renamed  ", NotificationCategory.Marketing, [NotificationChannel.Push, NotificationChannel.Push]);

        Assert.True(result.IsSuccess);
        Assert.Equal("Renamed", type.Name);
        Assert.Equal(NotificationCategory.Marketing, type.Category);
        Assert.Equal("push", type.EnabledChannels);
        Assert.NotNull(type.UpdatedAt);
    }

    [Theory]
    [InlineData("A", 1)]
    [InlineData("", 1)]
    [InlineData("Valid name", 0)]
    public async Task Update_WithInvalidData_FailsAndKeepsTheCurrentValues(string name, int category)
    {
        var type = await NotificationTypeFixture.CreateValidAsync();

        var result = type.Update(name, NotificationCategory.FromKey(category) ?? NotificationCategory.Undefined,
            [NotificationChannel.Email]);

        Assert.True(result.IsFailure);
        Assert.Equal("Budget limit reached", type.Name);
        Assert.Equal(NotificationCategory.Information, type.Category);
        Assert.Null(type.UpdatedAt);
    }

    [Fact]
    public async Task Update_WithAnUnsupportedChannel_Fails()
    {
        var type = await NotificationTypeFixture.CreateValidAsync();

        var result = type.Update("Valid name", NotificationCategory.Information, [NotificationChannel.Undefined]);

        Assert.True(result.IsFailure);
        Assert.Equal("email,in_app", type.EnabledChannels);
    }

    [Fact]
    public async Task IsChannelEnabled_ReflectsTheEnabledChannels()
    {
        var type = await NotificationTypeFixture.CreateValidAsync(NotificationChannel.Email);

        Assert.True(type.IsChannelEnabled(NotificationChannel.Email));
        Assert.False(type.IsChannelEnabled(NotificationChannel.Push));
    }

    [Fact]
    public void GetChannels_IgnoresUnknownNamesAndDuplicates()
    {
        var type = TypeWithRawChannels("Email, fax ,email,in_app");

        Assert.Equal([NotificationChannel.Email, NotificationChannel.InApp], type.GetChannels());
    }

    private static NotificationType TypeWithRawChannels(string raw)
    {
        var (_, type) = NotificationType.NewAsync(NotificationTypeId.New(), "raw_channels", "Raw channels",
            NotificationCategory.Information, [], skipValidations: true, Guid.NewGuid(),
            NotificationTypeFixture.CreateValidator(), CancellationToken.None).GetAwaiter().GetResult();
        typeof(NotificationType).GetProperty(nameof(NotificationType.EnabledChannels))!.SetValue(type, raw);
        return type!;
    }
}
