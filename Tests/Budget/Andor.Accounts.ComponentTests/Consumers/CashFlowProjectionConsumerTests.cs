using Andor.Accounts.Application.Realtime;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CashFlows.Repositories;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Service.Consumers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Accounts.ComponentTests.Consumers;

public sealed class CashFlowProjectionConsumerTests : IAsyncLifetime
{
    private static readonly DateTime March = new(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime April = new(2026, 4, 10, 0, 0, 0, DateTimeKind.Utc);

    private readonly AccountsApiFactory _factory = new();
    private readonly ServiceBusHarness _bus = new();
    private readonly RecordingNotifier _notifier = new();

    public CashFlowProjectionConsumerTests() => _factory.TestServices = services =>
    {
        services.RemoveAll<IAccountRealtimeNotifier>();
        _ = services.AddSingleton<IAccountRealtimeNotifier>(_notifier);
    };

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private CashFlowProjectionConsumer NewConsumer()
        => new(_bus.Client,
            Options.Create(new CashFlowProjectionSubscriptionOptions { TopicName = "andor-accounts-events", SubscriptionName = "cash-flow" }),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<CashFlowProjectionConsumer>.Instance);

    private async Task<Azure.Messaging.ServiceBus.ServiceBusReceivedMessage> SendAsync(CashFlowProjectionConsumer consumer,
        string subject, object body)
        => await _bus.DeliverAsync(consumer, subject, ServiceBusHarness.Json(body), TestContext.Current.CancellationToken);

    private static CashFlowMovementMessage Movement(Guid account, DateTime date, decimal value, MovementType type,
        MovementStatus status, bool affectsBalance = true)
        => new(account, Guid.NewGuid(), date, value, status.Key, type.Key, affectsBalance);

    private async Task<Andor.Accounts.Domain.CashFlows.CashFlow?> RowAsync(Guid account, int periodKey)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandsCashFlowRepository>()
            .GetByAccountAndPeriodAsync(AccountId.Load(account), periodKey, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AddedDeposit_CreatesTheMonthWithTheRevenueAndCompletesTheMessage()
    {
        var account = Guid.NewGuid();
        var consumer = NewConsumer();

        var message = await SendAsync(consumer, nameof(AccountFinancialMovementAddedDomainEvent),
            Movement(account, March, 500m, MovementType.MoneyDeposit, MovementStatus.Accomplished));

        var row = await RowAsync(account, 202603);
        Assert.NotNull(row);
        Assert.Equal(500m, row.MonthRevenues);
        Assert.Equal(500m, row.AccountBalance);
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task AddedMovement_PushesACashFlowChangeToTheAccountScreens()
    {
        var account = Guid.NewGuid();

        _ = await SendAsync(NewConsumer(), nameof(AccountFinancialMovementAddedDomainEvent),
            Movement(account, March, 10m, MovementType.MoneySpending, MovementStatus.Accomplished));

        var push = Assert.Single(_notifier.Pushes, p => p.AccountId == account);
        Assert.Equal([AccountChangeKinds.CashFlow], push.Kinds);
    }

    [Fact]
    public async Task RemovedMovement_ReversesItsContribution()
    {
        var account = Guid.NewGuid();
        var consumer = NewConsumer();
        var movement = Movement(account, March, 200m, MovementType.MoneySpending, MovementStatus.Accomplished);
        _ = await SendAsync(consumer, nameof(AccountFinancialMovementAddedDomainEvent), movement);

        _ = await SendAsync(consumer, nameof(AccountFinancialMovementRemovedDomainEvent), movement);

        var row = await RowAsync(account, 202603);
        Assert.NotNull(row);
        Assert.Equal(0m, row.Expenses);
        Assert.Equal(0m, row.AccountBalance);
    }

    [Fact]
    public async Task EditedMovement_ReplacesThePreviousValueAndStatus()
    {
        var account = Guid.NewGuid();
        var consumer = NewConsumer();
        _ = await SendAsync(consumer, nameof(AccountFinancialMovementAddedDomainEvent),
            Movement(account, March, 100m, MovementType.MoneySpending, MovementStatus.Expected));

        _ = await SendAsync(consumer, nameof(AccountFinancialMovementEditedDomainEvent),
            new CashFlowMovementEditedMessage(account, Guid.NewGuid(), March, MovementType.MoneySpending.Key,
                100m, MovementStatus.Expected.Key, 130m, MovementStatus.Accomplished.Key));

        var row = await RowAsync(account, 202603);
        Assert.NotNull(row);
        Assert.Equal(0m, row.ForecastExpenses);
        Assert.Equal(130m, row.Expenses);
        Assert.Equal(-130m, row.AccountBalance);
    }

    [Fact]
    public async Task EditedAcrossMonths_LeavesTheOldMonthAndEntersTheNewOne()
    {
        var account = Guid.NewGuid();
        var consumer = NewConsumer();
        _ = await SendAsync(consumer, nameof(AccountFinancialMovementAddedDomainEvent),
            Movement(account, March, 100m, MovementType.MoneySpending, MovementStatus.Accomplished));

        _ = await SendAsync(consumer, nameof(AccountFinancialMovementEditedDomainEvent),
            new CashFlowMovementEditedMessage(account, Guid.NewGuid(), April, MovementType.MoneySpending.Key,
                100m, MovementStatus.Accomplished.Key, 100m, MovementStatus.Accomplished.Key, PreviousDate: March,
                PreviousType: MovementType.MoneySpending.Key, PreviousAffectsBalance: true));

        Assert.Equal(0m, (await RowAsync(account, 202603))!.Expenses);
        Assert.Equal(100m, (await RowAsync(account, 202604))!.Expenses);
    }

    [Fact]
    public async Task EditedIntoACardPurchase_OnlyReversesWhatCounted()
    {
        var account = Guid.NewGuid();
        var consumer = NewConsumer();
        _ = await SendAsync(consumer, nameof(AccountFinancialMovementAddedDomainEvent),
            Movement(account, March, 100m, MovementType.MoneySpending, MovementStatus.Accomplished));

        _ = await SendAsync(consumer, nameof(AccountFinancialMovementEditedDomainEvent),
            new CashFlowMovementEditedMessage(account, Guid.NewGuid(), March, MovementType.MoneySpending.Key,
                100m, MovementStatus.Accomplished.Key, 100m, MovementStatus.Accomplished.Key, AffectsBalance: false,
                PreviousDate: March, PreviousType: MovementType.MoneySpending.Key, PreviousAffectsBalance: true));

        Assert.Equal(0m, (await RowAsync(account, 202603))!.Expenses);
    }

    [Fact]
    public async Task EditedCardPurchase_DoesNotTouchTheBalance()
    {
        var account = Guid.NewGuid();

        var message = await SendAsync(NewConsumer(), nameof(AccountFinancialMovementEditedDomainEvent),
            new CashFlowMovementEditedMessage(account, Guid.NewGuid(), March, MovementType.MoneySpending.Key,
                10m, MovementStatus.Accomplished.Key, 20m, MovementStatus.Accomplished.Key, AffectsBalance: false));

        Assert.Null(await RowAsync(account, 202603));
        Assert.DoesNotContain(_notifier.Pushes, p => p.AccountId == account);
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task CardPurchase_ReachesTheBalanceOnlyThroughItsInvoicePayment()
    {
        var account = Guid.NewGuid();

        var message = await SendAsync(NewConsumer(), nameof(AccountFinancialMovementAddedDomainEvent),
            Movement(account, March, 80m, MovementType.MoneySpending, MovementStatus.Accomplished, affectsBalance: false));

        Assert.Null(await RowAsync(account, 202603));
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task UnrelatedEvents_AreCompletedWithoutChangingAnything()
    {
        var account = Guid.NewGuid();

        var message = await SendAsync(NewConsumer(), "AccountCreatedDomainEvent",
            Movement(account, March, 80m, MovementType.MoneyDeposit, MovementStatus.Accomplished));

        Assert.Null(await RowAsync(account, 202603));
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task ANewMonth_OpensWithThePreviousMonthsClosingBalance()
    {
        var account = Guid.NewGuid();
        var consumer = NewConsumer();
        _ = await SendAsync(consumer, nameof(AccountFinancialMovementAddedDomainEvent),
            Movement(account, March, 300m, MovementType.MoneyDeposit, MovementStatus.Accomplished));

        _ = await SendAsync(consumer, nameof(AccountFinancialMovementAddedDomainEvent),
            Movement(account, April, 100m, MovementType.MoneySpending, MovementStatus.Accomplished));

        var april = await RowAsync(account, 202604);
        Assert.NotNull(april);
        Assert.Equal(300m, april.FinalBalancePreviousMonth);
        Assert.Equal(200m, april.AccountBalance);
    }

    [Fact]
    public async Task AMovementInAPastMonth_CascadesIntoTheLaterMonthsAlreadyProjected()
    {
        var account = Guid.NewGuid();
        var consumer = NewConsumer();
        _ = await SendAsync(consumer, nameof(AccountFinancialMovementAddedDomainEvent),
            Movement(account, April, 50m, MovementType.MoneyDeposit, MovementStatus.Accomplished));

        _ = await SendAsync(consumer, nameof(AccountFinancialMovementAddedDomainEvent),
            Movement(account, March, 1_000m, MovementType.MoneyDeposit, MovementStatus.Accomplished));

        var april = await RowAsync(account, 202604);
        Assert.NotNull(april);
        Assert.Equal(1_000m, april.FinalBalancePreviousMonth);
        Assert.Equal(1_050m, april.AccountBalance);
    }

    [Fact]
    public async Task APushThatFails_DoesNotUndoTheProjection()
    {
        var account = Guid.NewGuid();
        _notifier.Fail = true;

        var message = await SendAsync(NewConsumer(), nameof(AccountFinancialMovementAddedDomainEvent),
            Movement(account, March, 70m, MovementType.MoneyDeposit, MovementStatus.Accomplished));

        var row = await RowAsync(account, 202603);
        Assert.NotNull(row);
        Assert.Equal(70m, row.AccountBalance);
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Theory]
    [InlineData("", "sub")]
    [InlineData("topic", " ")]
    public void MissingSubscriptionSettings_StopTheServiceFromStarting(string topic, string subscription)
    {
        var options = Options.Create(new CashFlowProjectionSubscriptionOptions { TopicName = topic, SubscriptionName = subscription });

        var create = () => new CashFlowProjectionConsumer(_bus.Client, options,
            _factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<CashFlowProjectionConsumer>.Instance);

        _ = Assert.Throws<InvalidOperationException>(create);
    }

    [Fact]
    public async Task StartingTheService_StartsTheProcessor_AndStoppingItStopsTheProcessor()
    {
        var consumer = NewConsumer();

        await consumer.StartAsync(TestContext.Current.CancellationToken);
        await _bus.WaitForProcessingStartAsync(TestContext.Current.CancellationToken);
        await consumer.StopAsync(TestContext.Current.CancellationToken);

        _bus.Processor.Verify(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
        _bus.Processor.Verify(p => p.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
    }

    private sealed class RecordingNotifier : IAccountRealtimeNotifier
    {
        private readonly List<(Guid AccountId, IReadOnlyCollection<string> Kinds)> _pushes = [];

        public bool Fail { get; set; }

        public IReadOnlyList<(Guid AccountId, IReadOnlyCollection<string> Kinds)> Pushes
        {
            get
            {
                lock (_pushes)
                {
                    return [.. _pushes];
                }
            }
        }

        public Task ChangedAsync(Guid accountId, IReadOnlyCollection<string> kinds, Guid? byUserId, CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new InvalidOperationException("The hub is down.");
            }

            lock (_pushes)
            {
                _pushes.Add((accountId, kinds));
            }

            return Task.CompletedTask;
        }
    }
}
