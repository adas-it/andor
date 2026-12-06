using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CashFlows;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.TestsUtil;

namespace Andor.Accounts.Infrastructure.Tests;

/// <summary>The CashFlow read model is looked up by account and period; each read uses a fresh context, as the consumer does.</summary>
public class CommandsCashFlowRepositoryTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly AccountId _account = AccountId.New();

    private AccountsContext CreateContext()
        => new(InMemoryDbContextOptionsFactory.Create<AccountsContext>(_databaseName));

    private CommandsCashFlowRepository Repository() => new(CreateContext());

    private async Task<CashFlow> SaveAsync(int year, int month, decimal opening = 0m, AccountId? account = null)
    {
        var (_, row) = CashFlow.New(account ?? _account, Year.Load(year), Month.Load(month), opening);
        await Repository().PersistAsync(row!, TestContext.Current.CancellationToken);
        return row!;
    }

    [Fact]
    public async Task GetByAccountAndPeriod_FindsOnlyTheRowOfThatAccountAndMonth()
    {
        var march = await SaveAsync(2026, 3);
        _ = await SaveAsync(2026, 4);
        _ = await SaveAsync(2026, 3, account: AccountId.New());

        var found = await Repository().GetByAccountAndPeriodAsync(_account, 202603, TestContext.Current.CancellationToken);
        var missing = await Repository().GetByAccountAndPeriodAsync(_account, 202605, TestContext.Current.CancellationToken);

        Assert.Equal(march.Id, found?.Id);
        Assert.Null(missing);
    }

    [Fact]
    public async Task GetById_ReturnsTheRowOrNull()
    {
        var row = await SaveAsync(2026, 3);

        var found = await Repository().GetByIdAsync(row.Id, TestContext.Current.CancellationToken);
        var missing = await Repository().GetByIdAsync(Domain.CashFlows.ValueObjects.CashFlowId.New(), TestContext.Current.CancellationToken);

        Assert.Equal(row.Id, found?.Id);
        Assert.Null(missing);
    }

    // The InMemory provider cannot order by the PeriodKey struct (SQL Server orders its int column), so these two
    // queries are checked with a single qualifying row: what is asserted is which rows qualify, not their order.
    [Fact]
    public async Task GetLatestBefore_FindsTheEarlierMonthOfTheAccount_AndNullForTheFirstOne()
    {
        var january = await SaveAsync(2026, 1);
        _ = await SaveAsync(2026, 5);
        _ = await SaveAsync(2025, 12, account: AccountId.New());

        var before = await Repository().GetLatestBeforeAsync(_account, 202603, TestContext.Current.CancellationToken);
        var none = await Repository().GetLatestBeforeAsync(_account, 202601, TestContext.Current.CancellationToken);

        Assert.Equal(january.Id, before?.Id);
        Assert.Null(none);
    }

    [Fact]
    public async Task GetAfter_ListsOnlyTheLaterMonthsOfTheAccount()
    {
        _ = await SaveAsync(2026, 3);
        var april = await SaveAsync(2026, 4);
        _ = await SaveAsync(2026, 5, account: AccountId.New());

        var after = await Repository().GetAfterAsync(_account, 202603, TestContext.Current.CancellationToken);
        var nothingLater = await Repository().GetAfterAsync(_account, 202604, TestContext.Current.CancellationToken);

        Assert.Equal(april.Id, Assert.Single(after).Id);
        Assert.Empty(nothingLater);
    }

    [Fact]
    public async Task Persist_OfAnExistingRow_UpdatesItInsteadOfDuplicatingIt()
    {
        var row = await SaveAsync(2026, 3, opening: 10m);
        var loaded = await Repository().GetByIdAsync(row.Id, TestContext.Current.CancellationToken);
        loaded!.ApplyMovement(MovementType.MoneyDeposit, MovementStatus.Accomplished, 90m);

        await Repository().PersistAsync(loaded, TestContext.Current.CancellationToken);

        var all = await Repository().GetAfterAsync(_account, 202602, TestContext.Current.CancellationToken);
        var single = Assert.Single(all);
        Assert.Equal(100m, single.AccountBalance);
    }

    [Fact]
    public async Task MovementDates_OfAnAccountWithoutMovements_AreNull()
    {
        var first = await Repository().GetFirstMovementDateAsync(_account, TestContext.Current.CancellationToken);
        var latest = await Repository().GetLatestPeriodDateAsync(_account, TestContext.Current.CancellationToken);

        Assert.Null(first);
        Assert.Null(latest);
    }
}
