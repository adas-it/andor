using Andor.Communications.Domain.Messages;
using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Users;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Infrastructure.Context;
using Andor.TestsUtil;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Moq;

namespace Andor.Communications.Infrastructure.Tests;

/// <summary>Lookups, searches and upserts of the notification type, notification, recipient and inbox repositories.</summary>
public class CommunicationsRepositoriesTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _databaseName = Guid.NewGuid().ToString();

    private CommunicationContext CreateContext()
        => new(InMemoryDbContextOptionsFactory.Create<CommunicationContext>(_databaseName));

    private CommandsNotificationTypeRepository Types(IMemoryCache? cache = null)
        => new(CreateContext(), cache ?? new MemoryCache(new MemoryCacheOptions()));

    private static async Task<NotificationType> TypeAsync(string key)
    {
        var (_, type) = await NotificationType.NewAsync(NotificationTypeId.New(), key, "A type",
            NotificationCategory.Information, [NotificationChannel.Email], skipValidations: true, Guid.NewGuid(),
            new Mock<INotificationTypeValidator>().Object, TestContext.Current.CancellationToken);
        return type!;
    }

    private static Notification NotificationFor(NotificationType type, string email, string? trigger, DateTime createdAt, RecipientId? recipient = null)
    {
        var (_, notification) = Notification.New(type, [NotificationChannel.Email], recipient, email, "en", null, null,
            Guid.NewGuid().ToString(), trigger, createdAt);
        return notification!;
    }

    [Fact]
    public async Task TypesByKey_AreFoundIgnoringCase_AndKeyExistsReflectsTheStoredKeys()
    {
        var type = await TypeAsync("welcome");
        await Types().PersistAsync(type, TestContext.Current.CancellationToken);

        var found = await Types().GetByKeyAsync(" WELCOME ", TestContext.Current.CancellationToken);
        var missing = await Types().GetByKeyAsync("other", TestContext.Current.CancellationToken);

        found!.Id.Should().Be(type.Id);
        missing.Should().BeNull();
        (await Types().KeyExistsAsync("Welcome", TestContext.Current.CancellationToken)).Should().BeTrue();
        (await Types().KeyExistsAsync("other", TestContext.Current.CancellationToken)).Should().BeFalse();
    }

    [Fact]
    public async Task TypesByKey_AreServedFromTheCacheUntilTheTypeIsPersistedAgain()
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var type = await TypeAsync("welcome");
        await Types(cache).PersistAsync(type, TestContext.Current.CancellationToken);

        var first = await Types(cache).GetByKeyAsync("welcome", TestContext.Current.CancellationToken);
        var second = await Types(cache).GetByKeyAsync("welcome", TestContext.Current.CancellationToken);
        var updater = Types(cache);
        var loaded = await updater.GetForUpdateAsync(type.Id, TestContext.Current.CancellationToken);
        loaded!.Update("Renamed", NotificationCategory.Information, [NotificationChannel.Email]);
        await updater.PersistAsync(loaded, TestContext.Current.CancellationToken);
        var refreshed = await Types(cache).GetByKeyAsync("welcome", TestContext.Current.CancellationToken);

        second.Should().BeSameAs(first);
        refreshed!.Name.Should().Be("Renamed");
    }

    [Fact]
    public async Task ListAsync_ReturnsEveryTypeOrderedByKey()
    {
        await Types().PersistAsync(await TypeAsync("zeta"), TestContext.Current.CancellationToken);
        await Types().PersistAsync(await TypeAsync("alpha"), TestContext.Current.CancellationToken);

        var list = await Types().ListAsync(TestContext.Current.CancellationToken);

        list.Select(t => t.Key).Should().Equal("alpha", "zeta");
    }

    [Fact]
    public async Task SearchAsync_FiltersByTriggerStatusAndAge_NewestFirst_AndPages()
    {
        var type = await TypeAsync("welcome");
        var repository = new CommandsNotificationRepository(CreateContext());
        var old = NotificationFor(type, "old@example.com", "signup", Now.AddDays(-10));
        var recent = NotificationFor(type, "recent@example.com", "signup", Now.AddDays(-1));
        var other = NotificationFor(type, "other@example.com", "invite", Now);
        foreach (var notification in new[] { old, recent, other })
        {
            await new CommandsNotificationRepository(CreateContext()).PersistAsync(notification, TestContext.Current.CancellationToken);
        }

        var (bySignup, signupTotal) = await repository.SearchAsync(
            new NotificationSearchCriteria(null, null, null, "signup"), 1, 10, TestContext.Current.CancellationToken);
        var (recentSignup, _) = await repository.SearchAsync(
            new NotificationSearchCriteria(null, null, null, "signup", Now.AddDays(-5)), 1, 10, TestContext.Current.CancellationToken);
        var (pending, pendingTotal) = await repository.SearchAsync(
            new NotificationSearchCriteria(null, NotificationStatus.Pending, null), 1, 10, TestContext.Current.CancellationToken);
        var (sent, _) = await repository.SearchAsync(
            new NotificationSearchCriteria(null, NotificationStatus.Sent, null), 1, 10, TestContext.Current.CancellationToken);
        var (secondPage, allTotal) = await repository.SearchAsync(
            new NotificationSearchCriteria(null, null, null), 2, 2, TestContext.Current.CancellationToken);

        signupTotal.Should().Be(2);
        bySignup.Select(n => n.RecipientEmail).Should().Equal("recent@example.com", "old@example.com");
        recentSignup.Should().ContainSingle().Which.RecipientEmail.Should().Be("recent@example.com");
        pendingTotal.Should().Be(3);
        pending.Should().HaveCount(3).And.OnlyContain(n => n.Deliveries.Count == 1);
        sent.Should().BeEmpty();
        allTotal.Should().Be(3);
        secondPage.Should().ContainSingle().Which.RecipientEmail.Should().Be("old@example.com");
    }

    [Fact]
    public async Task Recipients_AreUpsertedAndFoundByIdOrEmail_WithoutDuplicates()
    {
        var id = RecipientId.New();
        var (_, recipient) = Recipient.New(id, "Ana", "ana@example.com", Guid.NewGuid(), true, false, true, true);
        await new CommandsRecipientRepository(CreateContext()).PersistAsync(recipient!, TestContext.Current.CancellationToken);

        var reader = new CommandsRecipientRepository(CreateContext());
        var loaded = await reader.GetByIdAsync(id, TestContext.Current.CancellationToken);
        loaded!.Update("Ana Maria", "ana@example.com", loaded.PreferredLanguageId, true, true, true, true);
        await reader.PersistAsync(loaded, TestContext.Current.CancellationToken);

        var byEmail = await new CommandsRecipientRepository(CreateContext()).GetByEmailAsync("ana@example.com", TestContext.Current.CancellationToken);
        var unknown = await new CommandsRecipientRepository(CreateContext()).GetByEmailAsync("nobody@example.com", TestContext.Current.CancellationToken);
        await using var verify = CreateContext();

        byEmail!.Name.Should().Be("Ana Maria");
        byEmail.MarketingOptIn.Should().BeTrue();
        unknown.Should().BeNull();
        (await verify.Recipient.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);
    }

    [Fact]
    public async Task Inbox_ListsOnlyTheRecipientsMessagesNewestFirst()
    {
        var recipient = RecipientId.New();
        var repository = new CommandsMessageRepository(CreateContext());
        var (_, first) = Message.New(recipient, "First", "Body");
        await repository.PersistAsync(first!, TestContext.Current.CancellationToken);
        await Task.Delay(25, TestContext.Current.CancellationToken);
        var (_, second) = Message.New(recipient, "Second", "Body", "account_invite", """{"a":"b"}""");
        await new CommandsMessageRepository(CreateContext()).PersistAsync(second!, TestContext.Current.CancellationToken);
        var (_, foreign) = Message.New(RecipientId.New(), "Not mine", "Body");
        await new CommandsMessageRepository(CreateContext()).PersistAsync(foreign!, TestContext.Current.CancellationToken);

        var inbox = await new CommandsMessageRepository(CreateContext()).GetByRecipientIdAsync(recipient, TestContext.Current.CancellationToken);

        inbox.Select(m => m.Title).Should().Equal("Second", "First");
        inbox[0].Type.Should().Be("account_invite");
        inbox[0].Data.Should().Be("""{"a":"b"}""");
    }
}
