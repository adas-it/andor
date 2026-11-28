using Andor.Communications.Domain.Events;
using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Tests.NotificationTypes;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.Notifications;

/// <summary>One notification fans out into one delivery per channel; retries only touch failed channels.</summary>
public class NotificationDeliveryTests
{
    private static readonly DateTime Now = new(2026, 7, 10, 12, 0, 0, DateTimeKind.Utc);

    private static async Task<(NotificationType Type, Notification Notification)> CreateAsync(
        RecipientId? recipientId, string? email, params NotificationChannel[] channels)
    {
        var type = await NotificationTypeFixture.CreateValidAsync(channels);
        foreach (var channel in channels)
        {
            type.AddTemplate(channel, "default", "en", "Subject", "Body", true);
        }

        var (result, notification) = Notification.New(type, channels, recipientId, email, "en",
            new Dictionary<string, string> { ["<name>"] = "Ana" }, null, $"key-{Guid.NewGuid():N}", "user_created", Now);

        Assert.True(result.IsSuccess);
        return (type, notification!);
    }

    [Fact]
    public async Task New_CreatesOneDeliveryPerChannel()
    {
        var (_, notification) = await CreateAsync(RecipientId.New(), "ana@example.com",
            NotificationChannel.Email, NotificationChannel.Push, NotificationChannel.InApp);

        Assert.Equal(3, notification.Deliveries.Count);
        Assert.All(notification.Deliveries, d => Assert.Equal(DeliveryStatus.Pending, d.Status));
        Assert.Equal(NotificationStatus.Pending, notification.Status);
        Assert.Equal("Ana", notification.Values["<name>"]);
    }

    [Fact]
    public async Task New_SkipsChannelsTheRecipientCannotReceive()
    {
        var (_, notification) = await CreateAsync(null, "ana@example.com", NotificationChannel.Email, NotificationChannel.InApp);

        Assert.Equal(DeliveryStatus.Pending, notification.Deliveries.Single(d => d.Channel == NotificationChannel.Email).Status);
        Assert.Equal(DeliveryStatus.Skipped, notification.Deliveries.Single(d => d.Channel == NotificationChannel.InApp).Status);
    }

    [Fact]
    public async Task New_WithoutRecipientOrIdempotencyKey_Fails()
    {
        var type = await NotificationTypeFixture.CreateValidAsync();

        var (noRecipient, _) = Notification.New(type, [NotificationChannel.Email], null, null, "en", null, null, "k", null, Now);
        var (noKey, _) = Notification.New(type, [NotificationChannel.Email], null, "a@b.c", "en", null, null, " ", null, Now);

        Assert.True(noRecipient.IsFailure);
        Assert.True(noKey.IsFailure);
    }

    [Fact]
    public async Task Status_ReflectsDeliveries_AndRetryResetsOnlyFailedChannels()
    {
        var (type, notification) = await CreateAsync(RecipientId.New(), "ana@example.com",
            NotificationChannel.Email, NotificationChannel.InApp);
        var email = notification.Deliveries.Single(d => d.Channel == NotificationChannel.Email);
        var inApp = notification.Deliveries.Single(d => d.Channel == NotificationChannel.InApp);
        var template = type.Templates.First();

        notification.MarkDeliveryFailed(email, "smtp down", template, Now);
        notification.MarkDeliverySent(inApp, template, Now);

        Assert.Equal(NotificationStatus.PartiallySent, notification.Status);

        Assert.True(notification.PrepareRetry(Now));

        Assert.Equal(DeliveryStatus.Pending, email.Status);
        Assert.True(email.NeedsDelivery);
        Assert.Equal(DeliveryStatus.Sent, inApp.Status);
        Assert.False(inApp.NeedsDelivery);
        Assert.Equal(NotificationStatus.Pending, notification.Status);

        notification.MarkDeliverySent(email, template, Now);

        Assert.Equal(NotificationStatus.Sent, notification.Status);
        Assert.Equal(2, email.Attempts);
        Assert.Equal(1, inApp.Attempts);
        Assert.False(notification.PrepareRetry(Now));
    }

    [Fact]
    public async Task RequestDispatch_RaisesEventOnlyWhileSomethingIsPending()
    {
        var (type, notification) = await CreateAsync(null, "ana@example.com", NotificationChannel.Email);
        var userId = Guid.NewGuid();

        notification.RequestDispatch(userId);
        var dispatch = Assert.IsType<NotificationDispatchRequested>(Assert.Single(notification.Events));
        Assert.Equal(notification.Id.Value, dispatch.NotificationId);

        notification.MarkDeliverySent(notification.Deliveries.Single(), type.Templates.First(), Now);
        notification.RequestDispatch(userId);

        Assert.Single(notification.Events);
    }
}
