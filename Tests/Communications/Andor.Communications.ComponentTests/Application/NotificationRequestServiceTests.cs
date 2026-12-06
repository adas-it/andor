using Andor.Communications.Application.Notifications;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Andor.Shared.Lookups;
using Moq;

namespace Andor.Communications.ComponentTests.Application;

/// <summary>Which requests are accepted, enriched, narrowed or refused before anything is stored.</summary>
public class NotificationRequestServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 6, 10, 0, 0, TimeSpan.Zero);

    private readonly Mock<ICommandsNotificationTypeRepository> _types = new();
    private readonly Mock<ICommandsNotificationRepository> _notifications = new();
    private readonly Mock<ICommandsRecipientRepository> _recipients = new();
    private Notification? _stored;

    public NotificationRequestServiceTests()
    {
        _notifications.Setup(r => r.PersistAsync(It.IsAny<Notification>(), It.IsAny<CancellationToken>()))
            .Callback<Notification, CancellationToken>((n, _) => _stored = n)
            .Returns(Task.CompletedTask);
    }

    private NotificationRequestService Service() => new(_types.Object, _notifications.Object, _recipients.Object, new ManualClock(Now));

    private async Task<NotificationType> GivenTypeAsync(NotificationCategory? category = null, params NotificationChannel[] channels)
    {
        var (_, type) = await NotificationType.NewAsync(NotificationTypeId.New(), "welcome", "Welcome",
            category ?? NotificationCategory.Information, channels.Length == 0 ? [NotificationChannel.Email, NotificationChannel.InApp] : channels,
            false, Guid.NewGuid(), new NotificationTypeValidator(), TestContext.Current.CancellationToken);
        _types.Setup(r => r.GetByKeyAsync("welcome", It.IsAny<CancellationToken>())).ReturnsAsync(type);
        _types.Setup(r => r.GetByIdAsync(type!.Id, It.IsAny<CancellationToken>())).ReturnsAsync(type);
        return type!;
    }

    private Recipient GivenRecipient(bool active = true, bool marketingOptIn = false, string email = "ana@example.com")
    {
        var (_, recipient) = Recipient.New(RecipientId.New(), "Ana", email, Language.English.Id, active, marketingOptIn, true, true);
        _recipients.Setup(r => r.GetByIdAsync(recipient!.Id, It.IsAny<CancellationToken>())).ReturnsAsync(recipient);
        _recipients.Setup(r => r.GetByEmailAsync(email, It.IsAny<CancellationToken>())).ReturnsAsync(recipient);
        return recipient!;
    }

    [Fact]
    public async Task Request_ForARegisteredUser_UsesTheirEmailLanguageAndName()
    {
        await GivenTypeAsync();
        var recipient = GivenRecipient();

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "Welcome", UserId: recipient.Id.Value),
            Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("ana@example.com", _stored!.RecipientEmail);
        Assert.Equal("en", _stored.ContentLanguage);
        Assert.Equal("Ana", _stored.Values["<name>"]);
        Assert.Equal(recipient.Id, _stored.RecipientId);
        Assert.Equal(2, result.Data!.Deliveries.Count);
        Assert.Single(_stored.Events);
    }

    [Fact]
    public async Task Request_ForAUserNotSyncedYet_IsRefusedWithRecipientNotFound()
    {
        await GivenTypeAsync();

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", UserId: Guid.NewGuid()),
            Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Equal(RequestCommunicationErrors.RecipientNotFound().Code, Assert.Single(result.Errors).Code);
        Assert.Null(_stored);
    }

    [Fact]
    public async Task Request_ForAnInactiveUser_IsRefused()
    {
        await GivenTypeAsync();
        var recipient = GivenRecipient(active: false);

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", UserId: recipient.Id.Value),
            Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Equal(RequestCommunicationErrors.RecipientInactive().Code, Assert.Single(result.Errors).Code);
        Assert.Null(_stored);
    }

    [Fact]
    public async Task Request_OfMarketing_WithoutOptIn_IsRefused_AndWithOptIn_IsAccepted()
    {
        await GivenTypeAsync(NotificationCategory.Marketing);
        var declined = GivenRecipient(marketingOptIn: false, email: "no@example.com");
        var accepted = GivenRecipient(marketingOptIn: true, email: "yes@example.com");

        var refused = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", UserId: declined.Id.Value),
            Guid.NewGuid(), TestContext.Current.CancellationToken);
        var allowed = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", UserId: accepted.Id.Value),
            Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Equal(RequestCommunicationErrors.MarketingConsentRequired().Code, Assert.Single(refused.Errors).Code);
        Assert.True(allowed.IsSuccess);
    }

    [Fact]
    public async Task Request_WithAnUnknownType_ReportsTypeNotFound()
    {
        _types.Setup(r => r.GetByKeyAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((NotificationType?)null);

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "nope", RecipientEmail: "a@example.com",
            ContentLanguage: "en"), Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Equal(NotificationErrors.TypeNotFound().Code, Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Request_WithoutATypeKeyOrId_ReportsTypeNotFound()
    {
        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "  ", RecipientEmail: "a@example.com"),
            Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Equal(NotificationErrors.TypeNotFound().Code, Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Request_ByTypeId_FindsTheType()
    {
        var type = await GivenTypeAsync();

        var result = await Service().RequestAsync(new RequestNotificationInput(TypeId: type.Id.Value,
            RecipientEmail: "someone@example.com", ContentLanguage: "pt"), Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("pt", _stored!.ContentLanguage);
    }

    [Fact]
    public async Task Request_WithATooLongIdempotencyKey_IsRefused()
    {
        await GivenTypeAsync();

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", RecipientEmail: "a@example.com",
            ContentLanguage: "en", IdempotencyKey: new string('k', Notification.IdempotencyKeyMaxLength + 1)),
            Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Equal(NotificationErrors.Validation().Code, Assert.Single(result.Errors).Code);
        Assert.Null(_stored);
    }

    [Fact]
    public async Task Request_WithoutRecipientData_IsRefused()
    {
        await GivenTypeAsync();

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", ContentLanguage: "en"),
            Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Equal(RequestCommunicationErrors.MissingRecipient().Code, Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Request_ByEmailOfAnUnknownAddressWithoutLanguage_UsesTheDefaultLanguageAndOnlyEmail()
    {
        await GivenTypeAsync();

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", RecipientEmail: "new@example.com"),
            Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(Language.Portuguese.ISO, _stored!.ContentLanguage);
        Assert.Equal(["email"], result.Data!.Deliveries.Select(d => d.Channel));
    }

    [Fact]
    public async Task Request_ByEmailOfAnInactiveUser_DoesNotEnrichFromTheRecipient()
    {
        await GivenTypeAsync();
        GivenRecipient(active: false, email: "off@example.com");

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", RecipientEmail: "off@example.com",
            ContentLanguage: "en"), Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Null(_stored!.RecipientId);
        Assert.DoesNotContain("<name>", _stored.Values.Keys);
    }

    [Fact]
    public async Task Request_WithAnUnknownChannelName_IsRefused()
    {
        await GivenTypeAsync();

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", RecipientEmail: "a@example.com",
            ContentLanguage: "en", Channels: ["fax"]), Guid.NewGuid(), TestContext.Current.CancellationToken);

        var error = Assert.Single(result.Errors);
        Assert.Equal(NotificationErrors.InvalidChannel().Code, error.Code);
        Assert.Contains("fax", error.InnerMessage);
    }

    [Fact]
    public async Task Request_ForAChannelTheTypeDoesNotEnable_IsRefusedWithNoChannel()
    {
        await GivenTypeAsync(null, NotificationChannel.Email);

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", RecipientEmail: "a@example.com",
            ContentLanguage: "en", Channels: ["push"]), Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Equal(NotificationErrors.NoChannel().Code, Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Request_ForATypeWithoutEnabledChannels_IsRefusedWithNoChannel()
    {
        var type = await GivenTypeAsync();
        typeof(NotificationType).GetProperty(nameof(NotificationType.EnabledChannels))!.SetValue(type, string.Empty);

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", RecipientEmail: "a@example.com",
            ContentLanguage: "en"), Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.Equal(NotificationErrors.NoChannel().Code, Assert.Single(result.Errors).Code);
    }

    [Fact]
    public async Task Request_WithAnAlreadyUsedIdempotencyKey_ReturnsTheStoredNotification()
    {
        var type = await GivenTypeAsync();
        var (_, existing) = Notification.New(type, [NotificationChannel.Email], null, "a@example.com", "en", null, null,
            "same-key", null, Now.UtcDateTime);
        _notifications.Setup(r => r.GetByIdempotencyKeyAsync("same-key", It.IsAny<CancellationToken>())).ReturnsAsync(existing);

        var result = await Service().RequestAsync(new RequestNotificationInput(Type: "welcome", RecipientEmail: "a@example.com",
            ContentLanguage: "en", IdempotencyKey: " same-key "), Guid.NewGuid(), TestContext.Current.CancellationToken);

        Assert.True(result.Data!.Duplicate);
        Assert.Equal(existing!.Id.Value, result.Data.NotificationId);
        Assert.Null(_stored);
    }
}
