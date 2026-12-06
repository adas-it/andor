using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.Tests.NotificationTypes;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.Notifications;

/// <summary>A notification is only accepted with a channel, an idempotency key and someone to send it to.</summary>
public class NotificationNewTests
{
    private static readonly DateTime Now = new(2026, 7, 10, 12, 0, 0, DateTimeKind.Utc);

    private static async Task<(Andor.Foundation.Domain.ValuesObjects.DomainResult Result, Notification? Notification)> NewAsync(
        IEnumerable<NotificationChannel> channels, string idempotencyKey, RecipientId? recipientId, string? email)
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        return Notification.New(type, channels, recipientId, email, "en", null, null, idempotencyKey, null, Now);
    }

    [Fact]
    public async Task New_WithoutChannels_Fails()
    {
        var (result, notification) = await NewAsync([], "key", null, "ana@example.com");

        Assert.True(result.IsFailure);
        Assert.Null(notification);
        Assert.Contains(result.Errors, e => e.FieldName == nameof(Notification.Deliveries));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task New_WithoutAnIdempotencyKey_Fails(string key)
    {
        var (result, notification) = await NewAsync([NotificationChannel.Email], key, null, "ana@example.com");

        Assert.True(result.IsFailure);
        Assert.Null(notification);
        Assert.Contains(result.Errors, e => e.FieldName == nameof(Notification.IdempotencyKey));
    }

    [Fact]
    public async Task New_WithATooLongIdempotencyKey_Fails()
    {
        var (result, _) = await NewAsync([NotificationChannel.Email], new string('k', Notification.IdempotencyKeyMaxLength + 1),
            null, "ana@example.com");

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task New_WithoutAnyRecipient_Fails()
    {
        var (result, notification) = await NewAsync([NotificationChannel.Email], "key", null, " ");

        Assert.True(result.IsFailure);
        Assert.Null(notification);
        Assert.Contains(result.Errors, e => e.FieldName == nameof(Notification.RecipientEmail));
    }

    [Fact]
    public async Task New_WithAnEmailAndABlankVariantAndTrigger_StoresThemTrimmedOrEmpty()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();

        var (result, notification) = Notification.New(type, [NotificationChannel.Email], null, " ana@example.com ", " en ",
            null, "  ", "key", "  ", Now);

        Assert.True(result.IsSuccess);
        Assert.Equal("ana@example.com", notification!.RecipientEmail);
        Assert.Equal("en", notification.ContentLanguage);
        Assert.Null(notification.RequestedVariant);
        Assert.Null(notification.Trigger);
        Assert.Empty(notification.Values);
    }
}
