using Andor.Communications.Application.Interfaces;
using Andor.Communications.Application.Notifications;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Communications.ComponentTests.Application;

/// <summary>
/// How a stored notification is delivered channel by channel: rendering, skips, failures and what is persisted.
/// Repositories and channel senders are replaced by mocks; the clock is fixed.
/// </summary>
public class NotificationDispatcherTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<ICommandsNotificationRepository> _notifications = new();
    private readonly Mock<ICommandsNotificationTypeRepository> _types = new();
    private readonly Mock<INotificationChannelSender> _email = Sender(NotificationChannel.Email);
    private readonly Mock<INotificationChannelSender> _inApp = Sender(NotificationChannel.InApp);
    private readonly List<ChannelMessage> _emailMessages = [];

    private static Mock<INotificationChannelSender> Sender(NotificationChannel channel)
    {
        var sender = new Mock<INotificationChannelSender>();
        sender.SetupGet(s => s.Channel).Returns(channel);
        sender.Setup(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChannelSendResult.Sent());
        return sender;
    }

    private const string AppUrl = "https://app.example.com";

    private NotificationDispatcher Dispatcher(params INotificationChannelSender[] senders)
        => new(_notifications.Object, _types.Object, senders, new ManualClock(Now),
            Options.Create(new AppLinksOptions { PublicUrl = AppUrl + "/" }),
            NullLogger<NotificationDispatcher>.Instance);

    private static async Task<NotificationType> PublishedTypeAsync()
    {
        var (_, type) = await NotificationType.NewAsync(NotificationTypeId.New(), "welcome", "Welcome",
            NotificationCategory.Information, [NotificationChannel.Email, NotificationChannel.InApp], false, Guid.NewGuid(),
            new NotificationTypeValidator(), TestContext.Current.CancellationToken);
        _ = type!.AddTemplate(NotificationChannel.Email, "default", "en", "Hi {{name}}", "Dear {{name}}", true);
        _ = type.AddTemplate(NotificationChannel.InApp, "default", "en", "Hi", "Hello {{name}} in app", true);
        return type;
    }

    private Notification Stored(NotificationType type, params NotificationChannel[] channels)
    {
        var (result, notification) = Notification.New(type, channels, RecipientId.New(), "ana@example.com", "en",
            new Dictionary<string, string> { ["{{name}}"] = "Ana" }, null, Guid.NewGuid().ToString(), "signup", Now.UtcDateTime);
        Assert.True(result.IsSuccess);
        _notifications.Setup(r => r.GetByIdAsync(notification!.Id, It.IsAny<CancellationToken>())).ReturnsAsync(notification);
        _types.Setup(r => r.GetByIdAsync(type.Id, It.IsAny<CancellationToken>())).ReturnsAsync(type);
        return notification!;
    }

    private static NotificationDelivery Delivery(Notification notification, NotificationChannel channel)
        => notification.Deliveries.Single(d => d.Channel == channel);

    [Fact]
    public async Task Dispatch_OfAnUnknownNotification_ReportsNotFound()
    {
        var result = await Dispatcher().DispatchAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(NotificationErrors.NotificationNotFound().Code, Assert.Single(result.Errors).Code);
        _notifications.Verify(r => r.PersistAsync(It.IsAny<Notification>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Dispatch_RendersEachChannelWithTheValues_MarksThemSent_AndSavesAfterEachDelivery()
    {
        var type = await PublishedTypeAsync();
        var notification = Stored(type, NotificationChannel.Email, NotificationChannel.InApp);
        _email.Setup(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()))
            .Callback<ChannelMessage, CancellationToken>((m, _) => _emailMessages.Add(m))
            .ReturnsAsync(ChannelSendResult.Sent());

        var result = await Dispatcher(_email.Object, _inApp.Object)
            .DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("sent", result.Data!.Status);
        var sent = Assert.Single(_emailMessages);
        Assert.Equal("Hi Ana", sent.Subject);
        Assert.Equal("Dear Ana", sent.Body);
        Assert.Equal("ana@example.com", sent.RecipientEmail);
        Assert.All(notification.Deliveries, d => Assert.Equal(DeliveryStatus.Sent, d.Status));
        Assert.Equal(Now.UtcDateTime, Delivery(notification, NotificationChannel.Email).SentAt);
        _notifications.Verify(r => r.PersistAsync(notification, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Dispatch_FillsAppUrl_WithTheWebAppAddress_WithoutPassingItOnAsData()
    {
        var (_, type) = await NotificationType.NewAsync(NotificationTypeId.New(), "privacy", "Privacy",
            NotificationCategory.Information, [NotificationChannel.Email], false, Guid.NewGuid(),
            new NotificationTypeValidator(), TestContext.Current.CancellationToken);
        _ = type!.AddTemplate(NotificationChannel.Email, "default", "en", "Hi {{name}}",
            "<a href=\"<app_url>/privacy-policy\">Privacy</a>", true);
        var notification = Stored(type, NotificationChannel.Email);
        _email.Setup(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()))
            .Callback<ChannelMessage, CancellationToken>((m, _) => _emailMessages.Add(m))
            .ReturnsAsync(ChannelSendResult.Sent());

        await Dispatcher(_email.Object).DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        var sent = Assert.Single(_emailMessages);
        Assert.Equal($"<a href=\"{AppUrl}/privacy-policy\">Privacy</a>", sent.Body);
        Assert.DoesNotContain(AppLinksOptions.AppUrlKey, sent.Values!.Keys);
    }

    [Fact]
    public async Task Dispatch_KeepsAnAppUrlTheNotificationCarries()
    {
        var (_, type) = await NotificationType.NewAsync(NotificationTypeId.New(), "custom", "Custom",
            NotificationCategory.Information, [NotificationChannel.Email], false, Guid.NewGuid(),
            new NotificationTypeValidator(), TestContext.Current.CancellationToken);
        _ = type!.AddTemplate(NotificationChannel.Email, "default", "en", "Hi", "<app_url>/x", true);
        var (result, notification) = Notification.New(type, [NotificationChannel.Email], RecipientId.New(),
            "ana@example.com", "en", new Dictionary<string, string> { ["<app_url>"] = "https://other.example" }, null,
            Guid.NewGuid().ToString(), "signup", Now.UtcDateTime);
        Assert.True(result.IsSuccess);
        _notifications.Setup(r => r.GetByIdAsync(notification!.Id, It.IsAny<CancellationToken>())).ReturnsAsync(notification);
        _types.Setup(r => r.GetByIdAsync(type.Id, It.IsAny<CancellationToken>())).ReturnsAsync(type);
        _email.Setup(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()))
            .Callback<ChannelMessage, CancellationToken>((m, _) => _emailMessages.Add(m))
            .ReturnsAsync(ChannelSendResult.Sent());

        await Dispatcher(_email.Object).DispatchAsync(notification!.Id.Value, TestContext.Current.CancellationToken);

        Assert.Equal("https://other.example/x", Assert.Single(_emailMessages).Body);
    }

    [Fact]
    public async Task Dispatch_NeverRepeatsADeliveryThatWasAlreadySent()
    {
        var type = await PublishedTypeAsync();
        var notification = Stored(type, NotificationChannel.Email);
        var dispatcher = Dispatcher(_email.Object);

        await dispatcher.DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);
        var second = await dispatcher.DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.True(second.IsSuccess);
        _email.Verify(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Dispatch_WhenAChannelThrows_MarksItFailedAndStillDeliversTheOthers()
    {
        var type = await PublishedTypeAsync();
        var notification = Stored(type, NotificationChannel.Email, NotificationChannel.InApp);
        _email.Setup(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMTP down"));

        var result = await Dispatcher(_email.Object, _inApp.Object)
            .DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.Equal(NotificationErrors.DeliveryFailed().Code, Assert.Single(result.Errors).Code);
        Assert.Equal("partially_sent", result.Data!.Status);
        var failed = Delivery(notification, NotificationChannel.Email);
        Assert.Equal(DeliveryStatus.Failed, failed.Status);
        Assert.Equal("SMTP down", failed.LastError);
        Assert.Equal(1, failed.Attempts);
        Assert.NotNull(failed.TemplateId);
        Assert.Equal(DeliveryStatus.Sent, Delivery(notification, NotificationChannel.InApp).Status);
    }

    [Fact]
    public async Task Dispatch_WhenAChannelSkips_RecordsTheReason()
    {
        var type = await PublishedTypeAsync();
        var notification = Stored(type, NotificationChannel.Email);
        _email.Setup(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChannelSendResult.Skipped("test address"));

        var result = await Dispatcher(_email.Object).DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(DeliveryStatus.Skipped, Delivery(notification, NotificationChannel.Email).Status);
        Assert.Equal("test address", Delivery(notification, NotificationChannel.Email).LastError);
        Assert.Equal("skipped", result.Data!.Status);
    }

    [Fact]
    public async Task Dispatch_WhenAChannelSkipsWithoutAReason_UsesTheDefaultReason()
    {
        var type = await PublishedTypeAsync();
        var notification = Stored(type, NotificationChannel.Email);
        _email.Setup(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChannelSendResult(ChannelSendOutcome.Skipped));

        await Dispatcher(_email.Object).DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.Equal("Skipped by channel.", Delivery(notification, NotificationChannel.Email).LastError);
    }

    [Fact]
    public async Task Dispatch_WhenTheTypeWasDeleted_SkipsEveryDelivery()
    {
        var type = await PublishedTypeAsync();
        var notification = Stored(type, NotificationChannel.Email);
        _types.Setup(r => r.GetByIdAsync(type.Id, It.IsAny<CancellationToken>())).ReturnsAsync((NotificationType?)null);

        var result = await Dispatcher(_email.Object).DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var delivery = Delivery(notification, NotificationChannel.Email);
        Assert.Equal(DeliveryStatus.Skipped, delivery.Status);
        Assert.Contains("no longer exists", delivery.LastError);
        _email.Verify(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _notifications.Verify(r => r.PersistAsync(notification, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Dispatch_WithoutATemplateInTheRecipientLanguage_SkipsTheDelivery()
    {
        var type = await PublishedTypeAsync();
        var notification = Stored(type, NotificationChannel.Email);
        _ = typeof(Notification).GetProperty(nameof(Notification.ContentLanguage))!.GetSetMethod(true)!
            .Invoke(notification, ["pt"]);

        await Dispatcher(_email.Object).DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.Equal(DeliveryStatus.Skipped, Delivery(notification, NotificationChannel.Email).Status);
        Assert.Contains("language 'pt'", Delivery(notification, NotificationChannel.Email).LastError);
        _email.Verify(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Dispatch_WithoutASenderForTheChannel_SkipsTheDelivery()
    {
        var type = await PublishedTypeAsync();
        var notification = Stored(type, NotificationChannel.Email, NotificationChannel.InApp);

        await Dispatcher(_inApp.Object).DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.Equal(DeliveryStatus.Skipped, Delivery(notification, NotificationChannel.Email).Status);
        Assert.Contains("has no sender", Delivery(notification, NotificationChannel.Email).LastError);
        Assert.Equal(DeliveryStatus.Sent, Delivery(notification, NotificationChannel.InApp).Status);
    }

    [Fact]
    public async Task Dispatch_WhenTheCallIsCancelled_DoesNotMarkTheDeliveryFailed()
    {
        var type = await PublishedTypeAsync();
        var notification = Stored(type, NotificationChannel.Email);
        _email.Setup(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            Dispatcher(_email.Object).DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken));

        Assert.Equal(DeliveryStatus.Pending, Delivery(notification, NotificationChannel.Email).Status);
    }

    private async Task<Notification> StoredTestAsync(Dictionary<string, TestChannelContent> content, NotificationType? type = null)
    {
        type ??= await PublishedTypeAsync();
        var notification = Stored(type, NotificationChannel.Email);
        notification.MarkAsTest(content);
        return notification;
    }

    [Fact]
    public async Task Dispatch_OfATestSend_SendsTheEditorContentRendered_WithoutAPublishedTemplate()
    {
        var notification = await StoredTestAsync(new() { ["email"] = new TestChannelContent("[TEST] Hi {{name}}", "Draft for {{name}}") });
        _email.Setup(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()))
            .Callback<ChannelMessage, CancellationToken>((m, _) => _emailMessages.Add(m))
            .ReturnsAsync(ChannelSendResult.Sent());

        var result = await Dispatcher(_email.Object).DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var sent = Assert.Single(_emailMessages);
        Assert.Equal("[TEST] Hi Ana", sent.Subject);
        Assert.Equal("Draft for Ana", sent.Body);
        Assert.Equal(DeliveryStatus.Sent, Delivery(notification, NotificationChannel.Email).Status);
        Assert.Null(Delivery(notification, NotificationChannel.Email).TemplateId);
    }

    [Fact]
    public async Task Dispatch_OfATestSendWithoutContentForTheChannel_SkipsIt()
    {
        var notification = await StoredTestAsync(new() { ["push"] = new TestChannelContent("Hi", "Body") });

        await Dispatcher(_email.Object).DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.Equal(DeliveryStatus.Skipped, Delivery(notification, NotificationChannel.Email).Status);
        Assert.Contains("No test content", Delivery(notification, NotificationChannel.Email).LastError);
        _email.Verify(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Dispatch_OfATestSendWhenTheChannelSkips_RecordsTheReason()
    {
        var notification = await StoredTestAsync(new() { ["email"] = new TestChannelContent("Hi", "Body") });
        _email.Setup(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ChannelSendResult.Skipped("blocked"));

        await Dispatcher(_email.Object).DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.Equal("blocked", Delivery(notification, NotificationChannel.Email).LastError);
        Assert.Equal(DeliveryStatus.Skipped, Delivery(notification, NotificationChannel.Email).Status);
    }

    [Fact]
    public async Task Dispatch_OfATestSendWhenTheChannelThrows_MarksItFailedWithoutATemplate()
    {
        var notification = await StoredTestAsync(new() { ["email"] = new TestChannelContent("Hi", "Body") });
        _email.Setup(s => s.SendAsync(It.IsAny<ChannelMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("boom"));

        var result = await Dispatcher(_email.Object).DispatchAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        var failed = Delivery(notification, NotificationChannel.Email);
        Assert.Equal(DeliveryStatus.Failed, failed.Status);
        Assert.Equal("boom", failed.LastError);
        Assert.Null(failed.TemplateId);
        Assert.Equal(NotificationErrors.DeliveryFailed().Code, Assert.Single(result.Errors).Code);
    }
}
