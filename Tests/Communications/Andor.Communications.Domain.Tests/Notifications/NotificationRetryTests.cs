using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.Tests.NotificationTypes;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.Notifications;

public class NotificationRetryTests
{
    private static readonly DateTime Now = new(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);

    private static async Task<Notification> CreateAsync()
    {
        var type = await NotificationTypeFixture.CreatePublishedAsync();
        var (result, notification) = Notification.New(type, [NotificationChannel.Email, NotificationChannel.InApp],
            RecipientId.Load(Guid.NewGuid()), "mei@example.com", "en", null, null, Guid.NewGuid().ToString("N"),
            "user_created", Now);
        Assert.True(result.IsSuccess);
        return notification!;
    }

    [Fact]
    public async Task New_CreatesOneDeliveryPerChannel()
    {
        var notification = await CreateAsync();

        Assert.Equal(2, notification.Deliveries.Count);
        Assert.All(notification.Deliveries, d => Assert.True(d.NeedsDelivery));
    }

    [Fact]
    public async Task Retry_OnlyRequeuesTheFailedChannel_AndNeverRepeatsASentOne()
    {
        var notification = await CreateAsync();
        var email = notification.Deliveries.Single(d => d.Channel == NotificationChannel.Email);
        var inApp = notification.Deliveries.Single(d => d.Channel == NotificationChannel.InApp);
        notification.MarkTestDeliverySent(email, Now);
        notification.MarkDeliveryFailed(inApp, "inbox unavailable", null, Now);

        Assert.Equal(NotificationStatus.PartiallySent, notification.Status);
        Assert.True(notification.PrepareRetry(Now));

        Assert.False(email.NeedsDelivery);
        Assert.Equal(1, email.Attempts);
        Assert.True(inApp.NeedsDelivery);
    }

    [Fact]
    public async Task Retry_WithNothingFailed_DoesNothing()
    {
        var notification = await CreateAsync();
        notification.Deliveries.ToList().ForEach(d => notification.MarkTestDeliverySent(d, Now));

        Assert.False(notification.PrepareRetry(Now));
        Assert.Equal(NotificationStatus.Sent, notification.Status);
    }

    [Fact]
    public async Task TestContent_IsPerChannel_AndOnlyForTestNotifications()
    {
        var notification = await CreateAsync();
        Assert.Null(notification.TestContentFor(NotificationChannel.Email));

        notification.MarkAsTest(new Dictionary<string, TestChannelContent>
        {
            ["email"] = new("[TEST] Over budget", "Body"),
        });

        Assert.True(notification.IsTest);
        Assert.Equal("[TEST] Over budget", notification.TestContentFor(NotificationChannel.Email)!.Subject);
        Assert.Null(notification.TestContentFor(NotificationChannel.InApp));
    }
}
