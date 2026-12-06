using Andor.Communications.Domain.Notifications;
using Andor.Communications.Domain.NotificationTypes;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Andor.Communications.Infrastructure.Context;
using Andor.TestsUtil;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Moq;

namespace Andor.Communications.Infrastructure.Tests;

/// <summary>
/// Exercises <see cref="CommandsNotificationTypeRepository"/> and <see cref="CommandsNotificationRepository"/>
/// against a real EF Core model (InMemory provider). Read-back assertions go through a separate
/// context/repository instance to mirror the fresh-DI-scope-per-command pattern used by the actors.
/// </summary>
public class CommandsNotificationTypeRepositoryTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();

    private CommunicationContext CreateContext()
        => new(InMemoryDbContextOptionsFactory.Create<CommunicationContext>(_databaseName));

    private static IMemoryCache CreateCache() => new MemoryCache(new MemoryCacheOptions());

    private CommandsNotificationTypeRepository CreateTypes(IMemoryCache? cache = null)
        => new(CreateContext(), cache ?? CreateCache());

    [Fact]
    public async Task GetByIdAsync_WhenTypeDoesNotExist_ReturnsNull()
    {
        var result = await CreateTypes().GetByIdAsync(NotificationTypeId.New(), CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task PersistAsync_RoundTripsChannelsTemplatesAndSelectionRules()
    {
        var type = await CreateValidTypeAsync();
        type.AddTemplate(NotificationChannel.Email, "default", "en", "Welcome", "Hello", true);
        type.AddTemplate(NotificationChannel.InApp, "default", "en", "Welcome", "Hello in app", true);
        type.AddSelectionRule("Halloween", "halloween", NotificationChannel.Email, 10, 25, 11, 1, 1, true);

        await CreateTypes().PersistAsync(type, CancellationToken.None);

        var persisted = await CreateTypes().GetByIdAsync(type.Id, CancellationToken.None);
        var byKey = await CreateTypes().GetByKeyAsync("welcome", CancellationToken.None);

        persisted!.GetChannels().Should().Equal(NotificationChannel.Email, NotificationChannel.InApp);
        persisted.Templates.Should().HaveCount(2);
        persisted.Templates.Should().ContainSingle(t => t.Channel == NotificationChannel.InApp && t.Body == "Hello in app");
        persisted.SelectionRules.Should().ContainSingle(r => r.Channel == NotificationChannel.Email && r.Variant == "halloween");
        byKey!.Id.Should().Be(type.Id);
        (await CreateTypes().KeyExistsAsync("welcome", CancellationToken.None)).Should().BeTrue();
    }

    [Fact]
    public async Task GetForUpdateAsync_ChangesArePersistedWithoutDuplicatingTheAggregate()
    {
        var type = await CreateValidTypeAsync();
        await CreateTypes().PersistAsync(type, CancellationToken.None);

        var secondScope = CreateTypes();
        var loaded = await secondScope.GetForUpdateAsync(type.Id, CancellationToken.None);
        loaded!.AddTemplate(NotificationChannel.Email, "halloween", "en", "Boo", "Body", false);
        await secondScope.PersistAsync(loaded, CancellationToken.None);

        await using var verify = CreateContext();
        (await verify.NotificationType.CountAsync(x => x.Id == type.Id, TestContext.Current.CancellationToken)).Should().Be(1);
        (await verify.NotificationTemplate.CountAsync(x => x.NotificationTypeId == type.Id, TestContext.Current.CancellationToken)).Should().Be(1);
    }

    [Fact]
    public async Task PersistAsync_InvalidatesTheCachedType()
    {
        var type = await CreateValidTypeAsync();
        var cache = CreateCache();
        var repository = CreateTypes(cache);

        await repository.PersistAsync(type, CancellationToken.None);
        var first = await repository.GetByIdAsync(type.Id, CancellationToken.None);
        var cached = await CreateTypes(cache).GetByIdAsync(type.Id, CancellationToken.None);
        cached.Should().BeSameAs(first);

        var updater = CreateTypes(cache);
        var loaded = await updater.GetForUpdateAsync(type.Id, CancellationToken.None);
        loaded!.Update("Renamed", NotificationCategory.Information, [NotificationChannel.Email]);
        await updater.PersistAsync(loaded, CancellationToken.None);

        var refreshed = await CreateTypes(cache).GetByIdAsync(type.Id, CancellationToken.None);
        refreshed!.Name.Should().Be("Renamed");
    }

    [Fact]
    public async Task NotificationRepository_PersistsDeliveriesAndFindsByIdempotencyKeyAndSearch()
    {
        var type = await CreateValidTypeAsync();
        await CreateTypes().PersistAsync(type, CancellationToken.None);
        var recipientId = RecipientId.New();
        var (_, notification) = Notification.New(type, [NotificationChannel.Email, NotificationChannel.InApp],
            recipientId, "ana@example.com", "en", new Dictionary<string, string> { ["<name>"] = "Ana" },
            null, "user-created:1", "user_created", DateTime.UtcNow);

        await new CommandsNotificationRepository(CreateContext()).PersistAsync(notification!, CancellationToken.None);

        var byKey = await new CommandsNotificationRepository(CreateContext())
            .GetByIdempotencyKeyAsync("user-created:1", CancellationToken.None);
        byKey!.Deliveries.Should().HaveCount(2);
        byKey.Values["<name>"].Should().Be("Ana");

        // A second scope updates a delivery in place (no duplicated rows).
        var updater = new CommandsNotificationRepository(CreateContext());
        var loaded = await updater.GetByIdAsync(notification!.Id, CancellationToken.None);
        loaded!.MarkDeliverySkipped(loaded.Deliveries.First(), "test", DateTime.UtcNow);
        await updater.PersistAsync(loaded, CancellationToken.None);

        await using (var verify = CreateContext())
        {
            (await verify.NotificationDelivery.CountAsync(d => d.NotificationId == notification.Id, TestContext.Current.CancellationToken)).Should().Be(2);
        }

        var search = new CommandsNotificationRepository(CreateContext());
        var (byEmail, total) = await search.SearchAsync(
            new NotificationSearchCriteria("welcome", null, "ana@"), 1, 10, CancellationToken.None);
        var (byRecipientId, _) = await search.SearchAsync(
            new NotificationSearchCriteria(null, null, recipientId.Value.ToString()), 1, 10, CancellationToken.None);
        var (none, noneTotal) = await search.SearchAsync(
            new NotificationSearchCriteria("resource_deleted", null, null), 1, 10, CancellationToken.None);

        total.Should().Be(1);
        byEmail.Should().ContainSingle();
        byRecipientId.Should().ContainSingle();
        noneTotal.Should().Be(0);
        none.Should().BeEmpty();
    }

    private static async Task<NotificationType> CreateValidTypeAsync()
    {
        var (_, type) = await NotificationType.NewAsync(
            NotificationTypeId.New(),
            "welcome",
            "Welcome",
            NotificationCategory.Information,
            [NotificationChannel.Email, NotificationChannel.InApp],
            skipValidations: true,
            userId: Guid.NewGuid(),
            validator: new Mock<INotificationTypeValidator>().Object,
            CancellationToken.None);

        return type!;
    }
}
