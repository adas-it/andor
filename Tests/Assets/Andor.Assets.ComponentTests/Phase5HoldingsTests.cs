using Andor.Assets.Application;
using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Assets.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Andor.Assets.ComponentTests;

public sealed class Phase5HoldingsTests
{
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
    private static readonly DateTime Now = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateOnly Today = new(2026, 12, 28);

    private static AssetsContext CreateContext()
    {
        var opts = new DbContextOptionsBuilder<AssetsContext>()
            .UseInMemoryDatabase($"assets-phase5-{Guid.NewGuid()}")
            .Options;
        return new AssetsContext(opts);
    }

    private sealed class FakeAccountsGateway : IAccountsGateway
    {
        public Task<PlanningAccess> GetAccessAsync(Guid accountId, CancellationToken cancellationToken)
            => Task.FromResult(new PlanningAccess(true, true, true, Guid.NewGuid(), "EUR", null));

        public Task<IReadOnlyDictionary<Guid, AssetMovementSummary>> GetAssetMovementsAsync(
            Guid accountId, int year, IReadOnlyList<(Guid AssetId, DateOnly ValueDate)> assets, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyDictionary<Guid, AssetMovementSummary>>(new Dictionary<Guid, AssetMovementSummary>());

        public Task<AccountsTransferResult?> CreateInvestmentTransferAsync(
            Guid accountId, Guid brokerId, string direction, decimal amount, DateOnly date, Guid? paymentMethodId, string? name, Guid transferId, CancellationToken cancellationToken)
            => Task.FromResult<AccountsTransferResult?>(new AccountsTransferResult(transferId, paymentMethodId ?? Guid.NewGuid()));

        public Task<AccountsTransferResult?> UpdateInvestmentTransferAsync(
            Guid accountId, Guid transferId, Guid brokerId, string direction, decimal amount, DateOnly date, Guid? paymentMethodId, string? name, CancellationToken cancellationToken)
            => Task.FromResult<AccountsTransferResult?>(new AccountsTransferResult(transferId, paymentMethodId ?? Guid.NewGuid()));

        public Task<bool> DeleteInvestmentTransferAsync(Guid accountId, Guid transferId, CancellationToken cancellationToken)
            => Task.FromResult(true);
    }

    [Fact]
    public void Average_price_matches_spec_examples_and_oversold_is_flagged()
    {
        var holdingId = Guid.NewGuid();
        var accountId = Guid.NewGuid();

        // Example 1: buy 2 @ 9.60 and 1 @ 10.20 => 3 units, average 9.80
        var (_, t1) = HoldingTrade.Create(holdingId, accountId, HoldingTradeKind.Buy, new DateOnly(2026, 1, 10), 2m, 9.60m, Now);
        var (_, t2) = HoldingTrade.Create(holdingId, accountId, HoldingTradeKind.Buy, new DateOnly(2026, 2, 10), 1m, 10.20m, Now);
        var pos1 = Holding.ComputePosition([t1!, t2!], 0m);
        Assert.Equal(3m, pos1.Quantity);
        Assert.Equal(9.80m, pos1.AveragePrice);
        Assert.Equal(29.40m, pos1.CurrentValue);
        Assert.False(pos1.Oversold);

        // Example 2: buy 5 @ 49, buy 3 @ 50.60, sell 2 @ 51 => 6 units, average 49.60, value @ 51.20 = 307.20
        var (_, b1) = HoldingTrade.Create(holdingId, accountId, HoldingTradeKind.Buy, new DateOnly(2026, 1, 1), 5m, 49m, Now);
        var (_, b2) = HoldingTrade.Create(holdingId, accountId, HoldingTradeKind.Buy, new DateOnly(2026, 2, 1), 3m, 50.60m, Now);
        var (_, s1) = HoldingTrade.Create(holdingId, accountId, HoldingTradeKind.Sell, new DateOnly(2026, 3, 1), 2m, 51m, Now);
        var pos2 = Holding.ComputePosition([b1!, b2!, s1!], 51.20m);
        Assert.Equal(6m, pos2.Quantity);
        Assert.Equal(49.60m, pos2.AveragePrice);
        Assert.Equal(307.20m, pos2.CurrentValue);
        Assert.False(pos2.Oversold);

        // Example 3: oversold => qty 0, oversold = true
        var (_, s2) = HoldingTrade.Create(holdingId, accountId, HoldingTradeKind.Sell, new DateOnly(2026, 4, 1), 10m, 50m, Now);
        var pos3 = Holding.ComputePosition([b1!, s2!], 50m);
        Assert.Equal(0m, pos3.Quantity);
        Assert.True(pos3.Oversold);
    }

    [Fact]
    public async Task Holdings_and_trades_crud_and_exchange_rates_work_end_to_end()
    {
        await using var ctx = CreateContext();
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var (_, broker) = Asset.Create(
            accountId,
            new AssetDetails("Trading 212", AssetType.Investment, null, 750m, Today, null, AssetLiquidity.Daily, "T212", null, null, false, null, null, null, null),
            Now);
        ctx.Assets.Add(broker!);
        await ctx.SaveChangesAsync();

        var brokerRepo = new BrokerRepository(ctx);
        var holdingRepo = new HoldingRepository(ctx);
        var clock = new FixedTimeProvider(new DateTimeOffset(Now));
        var service = new HoldingsService(holdingRepo, brokerRepo, new FakeAccountsGateway(), clock);

        var created = await service.CreateHoldingAsync(
            accountId,
            broker!.Id,
            new CreateHoldingInput("alzr11", "Alianza Trust", "real-estate-funds", null, 10.50m, Today,
                new HoldingTradeInput((int)HoldingTradeKind.Buy, new DateOnly(2026, 1, 10), 2m, 9.60m)),
            userId,
            CancellationToken.None);

        Assert.True(created.IsSuccess);
        Assert.Equal("ALZR11", created.Data!.Ticker);
        Assert.Equal(2m, created.Data.Quantity);
        Assert.Equal(9.60m, created.Data.AveragePrice);

        var afterBuy = await service.AddTradeAsync(
            accountId,
            broker.Id,
            created.Data.Id,
            new HoldingTradeInput((int)HoldingTradeKind.Buy, new DateOnly(2026, 2, 10), 1m, 10.20m),
            userId,
            CancellationToken.None);

        Assert.True(afterBuy.IsSuccess);
        Assert.Equal(3m, afterBuy.Data!.Quantity);
        Assert.Equal(9.80m, afterBuy.Data.AveragePrice);
        Assert.Equal(31.50m, afterBuy.Data.CurrentValue);

        var rateRes = await service.UpsertExchangeRateAsync(
            accountId,
            new UpsertExchangeRateInput("brl", 6m, Today),
            userId,
            CancellationToken.None);

        Assert.True(rateRes.IsSuccess);
        Assert.Equal("BRL", rateRes.Data!.Currency);
        Assert.Equal(6m, rateRes.Data.UnitsPerAccountUnit);

        var (_, domainRate) = ExchangeRate.Create(accountId, "BRL", 6m, Today, Now);
        Assert.Equal(100m, domainRate!.ConvertToAccountCurrency(600m));
    }

    [Fact]
    public async Task Deleting_part_detaches_holdings_and_merging_broker_moves_holdings()
    {
        await using var ctx = CreateContext();
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var (_, sourceBroker) = Asset.Create(
            accountId,
            new AssetDetails("Source Broker", AssetType.Investment, null, 500m, Today, null, AssetLiquidity.Daily, null, null, null, false, null, null, null, null),
            Now);
        var (_, targetBroker) = Asset.Create(
            accountId,
            new AssetDetails("Target Broker", AssetType.Investment, null, 300m, Today, null, AssetLiquidity.Daily, null, null, null, false, null, null, null, null),
            Now);
        ctx.Assets.AddRange(sourceBroker!, targetBroker!);
        await ctx.SaveChangesAsync();

        var brokerRepo = new BrokerRepository(ctx);
        var holdingRepo = new HoldingRepository(ctx);
        var clock = new FixedTimeProvider(new DateTimeOffset(Now));
        var brokersService = new BrokersService(brokerRepo, new FakeAccountsGateway(), clock, holdingRepo);
        var holdingsService = new HoldingsService(holdingRepo, brokerRepo, new FakeAccountsGateway(), clock);

        var partRes = await brokersService.CreatePartAsync(
            accountId, sourceBroker!.Id,
            new CreateBrokerPartInput((int)BrokerPartKind.Reserved, "Reserve", "#1e88e5", 200m),
            userId, CancellationToken.None);
        Assert.True(partRes.IsSuccess);

        var holdingRes = await holdingsService.CreateHoldingAsync(
            accountId, sourceBroker.Id,
            new CreateHoldingInput("CALMA", "Calm ETF", "safer-stocks", partRes.Data!.Id, 51.20m, Today,
                new HoldingTradeInput((int)HoldingTradeKind.Buy, Today, 6m, 49.60m)),
            userId, CancellationToken.None);
        Assert.True(holdingRes.IsSuccess);
        Assert.Equal(partRes.Data.Id, holdingRes.Data!.PartId);

        // Delete part => holding stays in broker with PartId == null
        var afterDeletePart = await brokersService.DeletePartAsync(
            accountId, sourceBroker.Id, partRes.Data.Id, userId, CancellationToken.None);
        Assert.True(afterDeletePart.IsSuccess);
        Assert.Single(afterDeletePart.Data!.Holdings!);
        Assert.Null(afterDeletePart.Data.Holdings![0].PartId);

        // Merge sourceBroker into targetBroker => holding moves to targetBroker
        var afterMerge = await brokersService.MergeAsync(
            accountId, sourceBroker.Id, new MergeBrokerInput(targetBroker!.Id), userId, CancellationToken.None);
        Assert.True(afterMerge.IsSuccess);
        Assert.Single(afterMerge.Data!.Holdings!);
        Assert.Equal(targetBroker.Id, afterMerge.Data.Holdings![0].BrokerId);
    }
}
