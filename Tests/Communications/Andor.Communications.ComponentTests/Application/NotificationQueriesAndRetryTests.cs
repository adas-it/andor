using Andor.Communications.Application;
using Andor.Communications.Application.Notifications;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Messages;
using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Moq;

namespace Andor.Communications.ComponentTests.Application;

public class NotificationQueriesAndRetryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<ICommandsNotificationRepository> _repository = new();

    private static Notification NewNotification(params NotificationChannel[] channels)
    {
        var (_, type) = NotificationType.NewAsync(NotificationTypeId.New(), "welcome", "Welcome", NotificationCategory.Information,
            channels, true, Guid.NewGuid(), new NotificationTypeValidator(), CancellationToken.None).GetAwaiter().GetResult();
        var (_, notification) = Notification.New(type!, channels, RecipientId.New(), "ana@example.com", "en", null, null,
            Guid.NewGuid().ToString(), null, Now.UtcDateTime);
        return notification!;
    }

    private NotificationCommandsService Commands() => new(_repository.Object, new ManualClock(Now));

    private static void Fail(Notification notification, NotificationChannel channel)
        => notification.MarkDeliveryFailed(notification.Deliveries.Single(d => d.Channel == channel), "down", null, Now.UtcDateTime);

    [Fact]
    public async Task Retry_OfAnUnknownNotification_ReportsNotFound()
    {
        var result = await Commands().RetryAsync(Guid.NewGuid(), Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Equal(NotificationErrors.NotificationNotFound().Code, Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Retry_RequeuesTheFailedChannelAndAsksForDispatch()
    {
        var notification = NewNotification(NotificationChannel.Email, NotificationChannel.InApp);
        notification.MarkDeliverySent(notification.Deliveries.Single(d => d.Channel == NotificationChannel.InApp),
            NotificationTemplateFor(notification), Now.UtcDateTime);
        Fail(notification, NotificationChannel.Email);
        _repository.Setup(r => r.GetByIdAsync(notification.Id, It.IsAny<CancellationToken>())).ReturnsAsync(notification);

        var result = await Commands().RetryAsync(notification.Id.Value, Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(DeliveryStatus.Pending, notification.Deliveries.Single(d => d.Channel == NotificationChannel.Email).Status);
        Assert.Equal(DeliveryStatus.Sent, notification.Deliveries.Single(d => d.Channel == NotificationChannel.InApp).Status);
        Assert.Contains(notification.Events, e => e is Domain.Events.NotificationDispatchRequested);
        _repository.Verify(r => r.PersistAsync(notification, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Retry_WhenNothingFailedOrPending_ChangesNothing()
    {
        var notification = NewNotification(NotificationChannel.Email);
        notification.MarkDeliverySkipped(notification.Deliveries.Single(), "skipped", Now.UtcDateTime);
        _repository.Setup(r => r.GetByIdAsync(notification.Id, It.IsAny<CancellationToken>())).ReturnsAsync(notification);

        var result = await Commands().RetryAsync(notification.Id.Value, Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("skipped", result.Data!.Status);
        _repository.Verify(r => r.PersistAsync(It.IsAny<Notification>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Retry_WhenStillPending_AsksForDispatchAgain()
    {
        var notification = NewNotification(NotificationChannel.Email);
        _repository.Setup(r => r.GetByIdAsync(notification.Id, It.IsAny<CancellationToken>())).ReturnsAsync(notification);

        await Commands().RetryAsync(notification.Id.Value, Guid.NewGuid(), TestContext.Current.CancellationToken);

        _repository.Verify(r => r.PersistAsync(notification, It.IsAny<CancellationToken>()), Times.Once);
    }

    private static NotificationTemplate NotificationTemplateFor(Notification notification)
    {
        var (_, type) = NotificationType.NewAsync(NotificationTypeId.New(), "x1", "Template holder", NotificationCategory.Information,
            [NotificationChannel.InApp], true, Guid.NewGuid(), new NotificationTypeValidator(), CancellationToken.None).GetAwaiter().GetResult();
        var (_, template) = type!.AddTemplate(NotificationChannel.InApp, "default", "en", "s", "b", true);
        return template!;
    }

    [Fact]
    public async Task Search_ClampsThePaging_NormalizesFilters_AndIgnoresAnUnknownStatus()
    {
        NotificationSearchCriteria? criteria = null;
        int? page = null, perPage = null;
        _repository.Setup(r => r.SearchAsync(It.IsAny<NotificationSearchCriteria>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<NotificationSearchCriteria, int, int, CancellationToken>((c, p, pp, _) => { criteria = c; page = p; perPage = pp; })
            .ReturnsAsync(([NewNotification(NotificationChannel.Email)], 1));

        var result = await new NotificationQueriesService(_repository.Object).SearchAsync(
            new NotificationSearchInput(Type: " WELCOME ", Status: 99, Recipient: " ana@example.com ", Trigger: " ", SinceDays: 7,
                Page: 0, PerPage: 1000), TestContext.Current.CancellationToken);

        Assert.Equal(1, page);
        Assert.Equal(100, perPage);
        Assert.Equal("welcome", criteria!.TypeKey);
        Assert.Null(criteria.Status);
        Assert.Equal("ana@example.com", criteria.Recipient);
        Assert.Null(criteria.Trigger);
        Assert.NotNull(criteria.CreatedSince);
        Assert.Equal(1, result.Data!.Total);
        Assert.Single(result.Data.Items);
    }

    [Fact]
    public async Task Search_WithAKnownStatusAndNoOtherFilter_PassesThemThrough()
    {
        NotificationSearchCriteria? criteria = null;
        _repository.Setup(r => r.SearchAsync(It.IsAny<NotificationSearchCriteria>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<NotificationSearchCriteria, int, int, CancellationToken>((c, _, _, _) => criteria = c)
            .ReturnsAsync(([], 0));

        await new NotificationQueriesService(_repository.Object).SearchAsync(
            new NotificationSearchInput(Status: (int)NotificationStatus.Failed, Trigger: "signup"), TestContext.Current.CancellationToken);

        Assert.Equal(NotificationStatus.Failed, criteria!.Status);
        Assert.Equal("signup", criteria.Trigger);
        Assert.Null(criteria.TypeKey);
        Assert.Null(criteria.CreatedSince);
    }

    [Fact]
    public async Task Get_OfAnUnknownNotification_ReportsNotFound_AndOfAStoredOneReturnsIt()
    {
        var notification = NewNotification(NotificationChannel.Email);
        _repository.Setup(r => r.GetByIdAsync(notification.Id, It.IsAny<CancellationToken>())).ReturnsAsync(notification);
        var service = new NotificationQueriesService(_repository.Object);

        var missing = await service.GetAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);
        var found = await service.GetAsync(notification.Id.Value, TestContext.Current.CancellationToken);

        Assert.Equal(NotificationErrors.NotificationNotFound().Code, Assert.Single(missing.Errors).Code);
        Assert.Equal(notification.Id.Value, found.Data!.Id);
    }

    [Fact]
    public async Task Inbox_ListsTheMessagesAndParsesTheirData_IgnoringBrokenJson()
    {
        var recipient = RecipientId.New();
        var (_, withData) = Message.New(recipient, "Invite", "Join us", "account_invite", """{"invite_id":"42"}""");
        var (_, broken) = Message.New(recipient, "Other", "Body", "other", "not json");
        var (_, plain) = Message.New(recipient, "Plain", "Body");
        var messages = new Mock<ICommandsMessageRepository>();
        messages.Setup(r => r.GetByRecipientIdAsync(recipient, It.IsAny<CancellationToken>()))
            .ReturnsAsync([withData!, broken!, plain!]);

        var result = await new MessageQueriesService(messages.Object).GetByRecipientAsync(recipient.Value,
            TestContext.Current.CancellationToken);

        var items = result.Data!;
        Assert.Equal("42", items[0].Data!["invite_id"]);
        Assert.Equal("account_invite", items[0].Type);
        Assert.Null(items[1].Data);
        Assert.Null(items[2].Data);
        Assert.Equal(["Invite", "Other", "Plain"], items.Select(i => i.Title));
    }
}
