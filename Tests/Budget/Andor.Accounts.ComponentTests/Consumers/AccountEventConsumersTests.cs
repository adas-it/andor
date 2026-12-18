using System.Text.Json;
using Andor.Accounts.Application.History;
using Andor.Accounts.Application.Realtime;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Infrastructure.Context;
using Andor.Accounts.Service.Consumers;
using Andor.Foundation.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Accounts.ComponentTests.Consumers;

/// <summary>The consumers of the account events: one job each, harmless when a message comes twice.</summary>
public sealed class AccountEventConsumersTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private readonly ServiceBusHarness _bus = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private IServiceScopeFactory Scopes => _factory.Services.GetRequiredService<IServiceScopeFactory>();

    private MovementHistoryConsumer MovementHistory(string subscription = "accounts-movement-history")
        => new(_bus.Client, Options.Create(new MovementHistorySubscriptionOptions { TopicName = "topic", SubscriptionName = subscription }),
            Scopes, NullLogger<MovementHistoryConsumer>.Instance);

    private async Task<List<T>> RowsAsync<T>() where T : class
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AccountsContext>().Set<T>().ToListAsync(TestContext.Current.CancellationToken);
    }

    private static AccountFinancialMovementRemovedDomainEvent Removed(MovementHistoryEntry? entry) => new()
    {
        Id = Guid.NewGuid(),
        FinancialMovementId = Guid.NewGuid(),
        MovementHistory = entry,
    };

    [Fact]
    public async Task MovementHistory_IsWrittenOnce_EvenWhenRedelivered()
    {
        var entry = new MovementHistoryEntry
        {
            Action = MovementEventAction.Deleted,
            ActorUserId = Guid.NewGuid(),
            Origin = MovementEventOrigin.Mobile,
            OccurredAt = DateTime.UtcNow,
            Diffs = [new MovementDiff("value", "1.00", null)],
        };
        var removed = Removed(entry);
        var consumer = MovementHistory();

        var first = await _bus.DeliverAsync(consumer, nameof(AccountFinancialMovementRemovedDomainEvent), ServiceBusHarness.Json(removed),
            TestContext.Current.CancellationToken);
        var second = await _bus.DeliverAsync(consumer, nameof(AccountFinancialMovementRemovedDomainEvent), ServiceBusHarness.Json(removed),
            TestContext.Current.CancellationToken);

        var row = Assert.Single(await RowsAsync<FinancialMovementEvent>());
        Assert.Equal(entry.Id, row.Id);
        Assert.Equal(removed.FinancialMovementId, row.FinancialMovementId);
        Assert.Equal(removed.Id, row.AccountId);
        Assert.Equal(MovementEventOrigin.Mobile, row.Origin);
        Assert.Equal("value", Assert.Single(row.Diffs).Field);
        _bus.VerifyCompleted(first, Times.Once());
        _bus.VerifyCompleted(second, Times.Once());
    }

    [Fact]
    public async Task MovementHistory_IgnoresAnEventWithoutOne()
    {
        var message = await _bus.DeliverAsync(MovementHistory(), nameof(AccountFinancialMovementRemovedDomainEvent),
            ServiceBusHarness.Json(Removed(null)), TestContext.Current.CancellationToken);

        Assert.Empty(await RowsAsync<FinancialMovementEvent>());
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task AccountHistory_IsWrittenFromTheEvent()
    {
        var consumer = new AccountHistoryConsumer(_bus.Client,
            Options.Create(new AccountHistorySubscriptionOptions { TopicName = "topic", SubscriptionName = "sub" }),
            Scopes, NullLogger<AccountHistoryConsumer>.Instance);
        var left = new AccountMemberRemovedDomainEvent
        {
            Id = Guid.NewGuid(),
            AccountHistory = new AccountHistoryEntry
            {
                Kind = AccountEventKinds.Members, Action = AccountEventActions.Left, OccurredAt = DateTime.UtcNow,
            },
        };

        _ = await _bus.DeliverAsync(consumer, nameof(AccountMemberRemovedDomainEvent), ServiceBusHarness.Json(left),
            TestContext.Current.CancellationToken);

        var row = Assert.Single(await RowsAsync<AccountEvent>());
        Assert.Equal(left.Id, row.AccountId);
        Assert.Equal(AccountEventActions.Left, row.Action);
    }

    [Theory]
    [InlineData("", "sub")]
    [InlineData("topic", " ")]
    public void MissingSubscriptionSettings_StopTheServiceFromStarting(string topic, string subscription)
        => Assert.Throws<InvalidOperationException>(() => new MovementNoticesConsumer(_bus.Client,
            Options.Create(new MovementNoticesSubscriptionOptions { TopicName = topic, SubscriptionName = subscription }),
            Scopes, NullLogger<MovementNoticesConsumer>.Instance));

    [Fact]
    public async Task StartingAndStopping_RunsTheProcessor()
    {
        var consumer = MovementHistory();

        await consumer.StartAsync(TestContext.Current.CancellationToken);
        await _bus.WaitForProcessingStartAsync(TestContext.Current.CancellationToken);
        await consumer.StopAsync(TestContext.Current.CancellationToken);

        _bus.Processor.Verify(p => p.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
    }

    private static (MovementNoticesSender Sender, List<(AccountNoticeDomainEvent Notice, string MessageId)> Sent) Notices(
        NoticeAudience? audience)
    {
        var sent = new List<(AccountNoticeDomainEvent, string)>();
        var audiences = new Mock<INoticeAudienceQuery>();
        audiences.Setup(x => x.AudienceAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(audience);
        var bus = new Mock<IMessageSenderInterface>();
        bus.Setup(x => x.RoutedQueueSendAsync(AccountNoticeDomainEvent.Queue, It.IsAny<object>(), It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, object, string, CancellationToken>((_, data, id, _) => sent.Add(((AccountNoticeDomainEvent)data, id)))
            .Returns(Task.CompletedTask);
        return (new MovementNoticesSender(audiences.Object, bus.Object), sent);
    }

    private static string RevertedBody(Guid user, Guid? editor, MovementEventAction action = MovementEventAction.Reverted)
        => JsonSerializer.Serialize(new AccountFinancialMovementEditedDomainEvent
        {
            Id = Guid.NewGuid(),
            UserId = user,
            MovementName = "Internet",
            RevertedEditorUserId = editor,
            MovementHistory = new MovementHistoryEntry { Action = action },
        });

    [Fact]
    public async Task ARevert_TellsWhoeverMadeTheEdit()
    {
        var editor = Guid.NewGuid();
        var (sender, sent) = Notices(new NoticeAudience("Home", [editor]));

        await sender.HandleAsync(nameof(AccountFinancialMovementEditedDomainEvent), RevertedBody(Guid.NewGuid(), editor),
            TestContext.Current.CancellationToken);

        var (notice, messageId) = Assert.Single(sent);
        Assert.Equal(editor, notice.UserId);
        Assert.Equal(AccountNoticeDomainEvent.EditReverted, notice.Type);
        Assert.Equal("Internet", notice.Values["<movement>"]);
        Assert.Equal("Home", notice.Values["<account>"]);
        Assert.Equal(notice.IdempotencyKey, messageId);
    }

    [Fact]
    public async Task NobodyIsToldAboutTheirOwnRevert_APlainEdit_OrWhenTheyLeft()
    {
        var editor = Guid.NewGuid();
        var (sender, sent) = Notices(new NoticeAudience("Home", [editor]));
        var (gone, goneSent) = Notices(new NoticeAudience("Home", []));
        const string subject = nameof(AccountFinancialMovementEditedDomainEvent);

        await sender.HandleAsync(subject, RevertedBody(editor, editor), TestContext.Current.CancellationToken);
        await sender.HandleAsync(subject, RevertedBody(Guid.NewGuid(), editor, MovementEventAction.Edited),
            TestContext.Current.CancellationToken);
        await gone.HandleAsync(subject, RevertedBody(Guid.NewGuid(), editor), TestContext.Current.CancellationToken);

        Assert.Empty(sent);
        Assert.Empty(goneSent);
    }

    [Fact]
    public async Task AnImport_TellsTheOtherMembers()
    {
        var importer = Guid.NewGuid();
        var other = Guid.NewGuid();
        var (sender, sent) = Notices(new NoticeAudience("Home", [importer, other]));
        var body = JsonSerializer.Serialize(new AccountFinancialMovementsImportedDomainEvent
        {
            Id = Guid.NewGuid(), UserId = importer, BatchId = Guid.NewGuid(), Count = 7, FileName = "a.csv",
        });

        await sender.HandleAsync(nameof(AccountFinancialMovementsImportedDomainEvent), body, TestContext.Current.CancellationToken);
        await sender.HandleAsync("AccountCreatedDomainEvent", body, TestContext.Current.CancellationToken);

        var (notice, _) = Assert.Single(sent);
        Assert.Equal(other, notice.UserId);
        Assert.Equal("7", notice.Values["<count>"]);
    }

    [Fact]
    public async Task TheNoticeAudience_IsTheAccountAndItsMembers()
    {
        await _factory.PublishPlansAsync(1, AccountsTestApi.FreePlan);
        var (accountId, _, owner) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        using var scope = _factory.Services.CreateScope();
        var audiences = scope.ServiceProvider.GetRequiredService<INoticeAudienceQuery>();

        var audience = await audiences.AudienceAsync(accountId, TestContext.Current.CancellationToken);

        Assert.Equal([owner.Id], audience!.MemberIds);
        Assert.NotEmpty(audience.AccountName);
        Assert.Null(await audiences.AudienceAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RealtimeHandler_PushesMovementAndCashFlowKinds_AndSwallowsHubFailures()
    {
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var notifier = new Mock<IAccountRealtimeNotifier>();
        IReadOnlyCollection<string>? pushedKinds = null;
        notifier.Setup(x => x.ChangedAsync(accountId, It.IsAny<IReadOnlyCollection<string>>(), userId, It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<string>, Guid?, CancellationToken>((_, kinds, _, _) => pushedKinds = kinds)
            .Returns(Task.CompletedTask);
        var handler = new AccountRealtimeHandler(notifier.Object, NullLogger<AccountRealtimeHandler>.Instance);

        await handler.HandleAsync(nameof(AccountFinancialMovementAddedDomainEvent),
            JsonSerializer.Serialize(new { Id = accountId, UserId = userId, AffectsBalance = true }),
            TestContext.Current.CancellationToken);

        Assert.NotNull(pushedKinds);
        Assert.Contains(AccountChangeKinds.Movements, pushedKinds);
        Assert.Contains(AccountChangeKinds.CashFlow, pushedKinds);

        // Non-balance-affecting movement pushes only Movements (not CashFlow).
        await handler.HandleAsync(nameof(AccountFinancialMovementAddedDomainEvent),
            JsonSerializer.Serialize(new { Id = accountId, UserId = userId, AffectsBalance = false }),
            TestContext.Current.CancellationToken);
        Assert.Equal([AccountChangeKinds.Movements], pushedKinds);

        // Edited movement that previously affected balance still pushes CashFlow even if it no longer does.
        await handler.HandleAsync(nameof(AccountFinancialMovementEditedDomainEvent),
            JsonSerializer.Serialize(new { Id = accountId, UserId = userId, AffectsBalance = false, PreviousAffectsBalance = true }),
            TestContext.Current.CancellationToken);
        Assert.Contains(AccountChangeKinds.CashFlow, pushedKinds!);

        // Hub failure is swallowed so consumer processing is not disrupted.
        var failing = new Mock<IAccountRealtimeNotifier>();
        failing.Setup(x => x.ChangedAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("The hub is down."));
        var failingHandler = new AccountRealtimeHandler(failing.Object, NullLogger<AccountRealtimeHandler>.Instance);

        await failingHandler.HandleAsync(nameof(AccountFinancialMovementRemovedDomainEvent),
            JsonSerializer.Serialize(new { Id = accountId, AffectsBalance = true }),
            TestContext.Current.CancellationToken);

        failing.VerifyAll();
    }

    [Fact]
    public async Task RealtimeHandler_IgnoresUnknownEventsAndInvalidJson()
    {
        var notifier = new Mock<IAccountRealtimeNotifier>();
        var handler = new AccountRealtimeHandler(notifier.Object, NullLogger<AccountRealtimeHandler>.Instance);

        await handler.HandleAsync("UnknownEvent", JsonSerializer.Serialize(new { Id = Guid.NewGuid() }), TestContext.Current.CancellationToken);
        await handler.HandleAsync(nameof(AccountFinancialMovementAddedDomainEvent), "not-json", TestContext.Current.CancellationToken);
        await handler.HandleAsync(nameof(AccountFinancialMovementAddedDomainEvent), JsonSerializer.Serialize(new { Id = Guid.Empty }), TestContext.Current.CancellationToken);

        notifier.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AccountRealtimeConsumer_DeliversEventsToHandler()
    {
        var consumer = new AccountRealtimeConsumer(_bus.Client,
            Options.Create(new AccountRealtimeSubscriptionOptions { TopicName = "topic", SubscriptionName = "accounts-realtime" }),
            Scopes, NullLogger<AccountRealtimeConsumer>.Instance);

        var msg = await _bus.DeliverAsync(consumer, nameof(AccountFinancialMovementRemovedDomainEvent),
            ServiceBusHarness.Json(Removed(null)), TestContext.Current.CancellationToken);

        _bus.VerifyCompleted(msg, Times.Once());
    }
}
