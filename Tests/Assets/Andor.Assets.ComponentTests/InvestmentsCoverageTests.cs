using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Andor.Assets.Application;
using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Assets.Infrastructure;
using Andor.Assets.RestApi;
using Andor.Foundation.Contracts.Results;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Andor.Assets.ComponentTests;

public sealed class InvestmentsCoverageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AccountsGateway_CoversAccessMovementsAndTransfers()
    {
        var accountId = Guid.NewGuid();
        var brokerId = Guid.NewGuid();
        var transferId = Guid.NewGuid();
        var pmId = Guid.NewGuid();
        var assetId = Guid.NewGuid();

        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        accessor.HttpContext.Request.Headers.Authorization = "Bearer token";

        var okHandler = new StubHandler(req =>
        {
            var path = req.RequestUri!.PathAndQuery;
            if (path.Contains("planning-access"))
            {
                return JsonResp(HttpStatusCode.OK, new { data = new { isMember = true, canView = true, canEdit = true, billingOwnerId = Guid.NewGuid(), currency = "BRL", assetsMax = 10 } });
            }
            if (path.Contains("asset-movements"))
            {
                return JsonResp(HttpStatusCode.OK, new { data = new[] { new AssetMovementSummary(assetId, 100m, 20m, 10, 5m) } });
            }
            if (path.Contains("transfers") && req.Method != HttpMethod.Delete)
            {
                return JsonResp(HttpStatusCode.OK, new { data = new AccountsTransferResult(transferId, pmId) });
            }
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var gw = new AccountsGateway(new HttpClient(okHandler) { BaseAddress = new Uri("https://accounts.local/") }, accessor, NullLogger<AccountsGateway>.Instance);

        var access = await gw.GetAccessAsync(accountId, Token);
        access.CanEdit.Should().BeTrue();
        // Second call hits cache
        (await gw.GetAccessAsync(accountId, Token)).CanEdit.Should().BeTrue();

        (await gw.GetAssetMovementsAsync(accountId, 2026, [], Token)).Should().BeEmpty();
        var moves = await gw.GetAssetMovementsAsync(accountId, 2026, [(assetId, new DateOnly(2026, 1, 1))], Token);
        moves.Should().ContainKey(assetId);

        (await gw.CreateInvestmentTransferAsync(accountId, brokerId, "deposit", 100m, new DateOnly(2026, 6, 1), pmId, "Dep", transferId, Token))!.MovementId.Should().Be(transferId);
        (await gw.UpdateInvestmentTransferAsync(accountId, transferId, brokerId, "deposit", 120m, new DateOnly(2026, 6, 2), pmId, "Dep2", Token))!.MovementId.Should().Be(transferId);
        (await gw.DeleteInvestmentTransferAsync(accountId, transferId, Token)).Should().BeTrue();

        // Failure & exception paths
        var failGw = new AccountsGateway(new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest))) { BaseAddress = new Uri("https://accounts.local/") }, accessor, NullLogger<AccountsGateway>.Instance);
        (await failGw.GetAccessAsync(accountId, Token)).IsMember.Should().BeFalse();
        (await failGw.DeleteInvestmentTransferAsync(accountId, transferId, Token)).Should().BeFalse();

        var errGw = new AccountsGateway(new HttpClient(new StubHandler(_ => throw new HttpRequestException("down"))) { BaseAddress = new Uri("https://accounts.local/") }, accessor, NullLogger<AccountsGateway>.Instance);
        (await errGw.GetAccessAsync(accountId, Token)).IsMember.Should().BeFalse();
        (await errGw.DeleteInvestmentTransferAsync(accountId, transferId, Token)).Should().BeFalse();
    }

    [Fact]
    public async Task BrokersController_AllEndpoints_DelegateToServices()
    {
        var accountId = Guid.NewGuid();
        var brokerId = Guid.NewGuid();
        var entryId = Guid.NewGuid();
        var partId = Guid.NewGuid();
        var holdingId = Guid.NewGuid();
        var tradeId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var brokers = new Mock<IBrokersService>();
        var holdings = new Mock<IHoldingsService>();

        brokers.Setup(s => s.ListAsync(accountId, Token)).ReturnsAsync(ApplicationResult<List<BrokerSummaryOutput>?>.Success(Data: []));
        brokers.Setup(s => s.GetAsync(accountId, brokerId, userId, Token)).ReturnsAsync(ApplicationResult<BrokerDetailOutput?>.Success(Data: null));
        brokers.Setup(s => s.UpdateBalanceAsync(accountId, brokerId, It.IsAny<UpdateBrokerBalanceInput>(), userId, Token)).ReturnsAsync(ApplicationResult<BrokerDetailOutput?>.Success(Data: null));
        brokers.Setup(s => s.CreateTransferAsync(accountId, brokerId, It.IsAny<BrokerTransferInput>(), userId, Token)).ReturnsAsync(ApplicationResult<BrokerDetailOutput?>.Success(Data: null));
        brokers.Setup(s => s.UpdateTransferAsync(accountId, brokerId, entryId, It.IsAny<BrokerTransferInput>(), userId, Token)).ReturnsAsync(ApplicationResult<BrokerDetailOutput?>.Success(Data: null));
        brokers.Setup(s => s.DeleteTransferAsync(accountId, brokerId, entryId, userId, Token)).ReturnsAsync(ApplicationResult<BrokerDetailOutput?>.Success(Data: null));
        brokers.Setup(s => s.CreatePartAsync(accountId, brokerId, It.IsAny<CreateBrokerPartInput>(), userId, Token)).ReturnsAsync(ApplicationResult<BrokerPartOutput?>.Success(Data: null));
        brokers.Setup(s => s.UpdatePartAsync(accountId, brokerId, partId, It.IsAny<UpdateBrokerPartInput>(), userId, Token)).ReturnsAsync(ApplicationResult<BrokerPartOutput?>.Success(Data: null));
        brokers.Setup(s => s.DeletePartAsync(accountId, brokerId, partId, userId, Token)).ReturnsAsync(ApplicationResult<BrokerDetailOutput?>.Success(Data: null));
        brokers.Setup(s => s.UpdatePartValuesAsync(accountId, brokerId, It.IsAny<UpdateBrokerPartValuesInput>(), userId, Token)).ReturnsAsync(ApplicationResult<BrokerDetailOutput?>.Success(Data: null));
        brokers.Setup(s => s.SavePartTargetsAsync(accountId, brokerId, partId, It.IsAny<SaveBrokerPartTargetsInput>(), userId, Token)).ReturnsAsync(ApplicationResult<BrokerPartOutput?>.Success(Data: null));
        brokers.Setup(s => s.MergeAsync(accountId, brokerId, It.IsAny<MergeBrokerInput>(), userId, Token)).ReturnsAsync(ApplicationResult<BrokerDetailOutput?>.Success(Data: null));
        brokers.Setup(s => s.ListPartsBySubjectAsync(accountId, null, null, Token)).ReturnsAsync(ApplicationResult<List<BrokerPartBySubjectOutput>?>.Success(Data: []));

        holdings.Setup(s => s.ListByBrokerAsync(accountId, brokerId, Token)).ReturnsAsync(ApplicationResult<IReadOnlyList<HoldingOutput>>.Success(Data: []));
        holdings.Setup(s => s.CreateHoldingAsync(accountId, brokerId, It.IsAny<CreateHoldingInput>(), userId, Token)).ReturnsAsync(ApplicationResult<HoldingOutput>.Failure([new ErrorModel(1, "e", "")]));
        holdings.Setup(s => s.UpdateHoldingAsync(accountId, brokerId, holdingId, It.IsAny<UpdateHoldingInput>(), userId, Token)).ReturnsAsync(ApplicationResult<HoldingOutput>.Failure([new ErrorModel(1, "e", "")]));
        holdings.Setup(s => s.DeleteHoldingAsync(accountId, brokerId, holdingId, userId, Token)).ReturnsAsync(ApplicationResult<object?>.Success(Data: null));
        holdings.Setup(s => s.AddTradeAsync(accountId, brokerId, holdingId, It.IsAny<HoldingTradeInput>(), userId, Token)).ReturnsAsync(ApplicationResult<HoldingOutput>.Failure([new ErrorModel(1, "e", "")]));
        holdings.Setup(s => s.UpdateTradeAsync(accountId, brokerId, holdingId, tradeId, It.IsAny<HoldingTradeInput>(), userId, Token)).ReturnsAsync(ApplicationResult<HoldingOutput>.Failure([new ErrorModel(1, "e", "")]));
        holdings.Setup(s => s.DeleteTradeAsync(accountId, brokerId, holdingId, tradeId, userId, Token)).ReturnsAsync(ApplicationResult<HoldingOutput>.Failure([new ErrorModel(1, "e", "")]));
        holdings.Setup(s => s.ListExchangeRatesAsync(accountId, Token)).ReturnsAsync(ApplicationResult<IReadOnlyList<ExchangeRateOutput>>.Success(Data: []));
        holdings.Setup(s => s.UpsertExchangeRateAsync(accountId, It.IsAny<UpsertExchangeRateInput>(), userId, Token)).ReturnsAsync(ApplicationResult<ExchangeRateOutput>.Failure([new ErrorModel(1, "e", "")]));

        var ctrl = new BrokersController(brokers.Object, holdings.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())]))
                }
            }
        };

        (await ctrl.List(accountId, Token)).Should().NotBeNull();
        (await ctrl.Get(accountId, brokerId, Token)).Should().NotBeNull();
        (await ctrl.UpdateBalance(accountId, brokerId, new UpdateBrokerBalanceInput(100m), Token)).Should().NotBeNull();
        (await ctrl.CreateTransfer(accountId, brokerId, new BrokerTransferInput("deposit", 100m, new DateOnly(2026, 6, 1)), Token)).Should().NotBeNull();
        (await ctrl.UpdateTransfer(accountId, brokerId, entryId, new BrokerTransferInput("deposit", 120m, new DateOnly(2026, 6, 1)), Token)).Should().NotBeNull();
        (await ctrl.DeleteTransfer(accountId, brokerId, entryId, Token)).Should().NotBeNull();
        (await ctrl.CreatePart(accountId, brokerId, new CreateBrokerPartInput(0, "P", "#fff", 10m), Token)).Should().NotBeNull();
        (await ctrl.UpdatePart(accountId, brokerId, partId, new UpdateBrokerPartInput("P2"), Token)).Should().NotBeNull();
        (await ctrl.DeletePart(accountId, brokerId, partId, Token)).Should().NotBeNull();
        (await ctrl.UpdatePartValues(accountId, brokerId, new UpdateBrokerPartValuesInput([]), Token)).Should().NotBeNull();
        (await ctrl.SavePartTargets(accountId, brokerId, partId, new SaveBrokerPartTargetsInput([]), Token)).Should().NotBeNull();
        (await ctrl.Merge(accountId, brokerId, new MergeBrokerInput(Guid.NewGuid()), Token)).Should().NotBeNull();
        (await ctrl.PartsBySubject(accountId, null, null, Token)).Should().NotBeNull();
        (await ctrl.ListHoldings(accountId, brokerId, Token)).Should().NotBeNull();
        (await ctrl.CreateHolding(accountId, brokerId, new CreateHoldingInput("AAPL", "Apple", "stocks", null, 100m, null, null), Token)).Should().NotBeNull();
        (await ctrl.UpdateHolding(accountId, brokerId, holdingId, new UpdateHoldingInput("AAPL", "Apple", "stocks", null, 110m, null), Token)).Should().NotBeNull();
        (await ctrl.DeleteHolding(accountId, brokerId, holdingId, Token)).Should().NotBeNull();
        (await ctrl.AddTrade(accountId, brokerId, holdingId, new HoldingTradeInput(0, new DateOnly(2026, 6, 1), 1m, 100m), Token)).Should().NotBeNull();
        (await ctrl.UpdateTrade(accountId, brokerId, holdingId, tradeId, new HoldingTradeInput(0, new DateOnly(2026, 6, 1), 2m, 100m), Token)).Should().NotBeNull();
        (await ctrl.DeleteTrade(accountId, brokerId, holdingId, tradeId, Token)).Should().NotBeNull();
        (await ctrl.ListExchangeRates(accountId, Token)).Should().NotBeNull();
        (await ctrl.UpsertExchangeRate(accountId, new UpsertExchangeRateInput("USD", 5.5m, null), Token)).Should().NotBeNull();
    }

    [Fact]
    public async Task BrokersService_EndToEnd_CoversAllOperationsAndValidations()
    {
        var opts = new DbContextOptionsBuilder<AssetsContext>()
            .UseInMemoryDatabase($"assets-brokers-cov-{Guid.NewGuid():N}")
            .Options;
        await using var db = new AssetsContext(opts);
        var brokerRepo = new BrokerRepository(db);
        var holdingRepo = new HoldingRepository(db);

        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var pmId = Guid.NewGuid();
        var subjectId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);

        // Create two broker assets (Investment type)
        var (_, b1) = Asset.Create(accountId, new AssetDetails("XP", AssetType.Investment, null, 1000m, today, null, AssetLiquidity.Daily, "XP Inc", null, null, false, null, null, null, null), now);
        var (_, b2) = Asset.Create(accountId, new AssetDetails("BTG", AssetType.Investment, null, 500m, today, null, AssetLiquidity.Daily, "BTG Pactual", null, null, false, null, null, null, null), now);
        db.Assets.AddRange(b1!, b2!);
        await db.SaveChangesAsync(Token);

        var gw = new Mock<IAccountsGateway>();
        gw.Setup(g => g.GetAccessAsync(accountId, Token)).ReturnsAsync(new PlanningAccess(true, true, true, userId, "BRL", null));
        gw.Setup(g => g.CreateInvestmentTransferAsync(accountId, It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<DateOnly>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<Guid>(), Token))
            .ReturnsAsync((Guid _, Guid _, string _, decimal _, DateOnly _, Guid? _, string? _, Guid tid, CancellationToken _) => new AccountsTransferResult(tid, pmId));
        gw.Setup(g => g.UpdateInvestmentTransferAsync(accountId, It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<decimal>(), It.IsAny<DateOnly>(), It.IsAny<Guid?>(), It.IsAny<string?>(), Token))
            .ReturnsAsync((Guid _, Guid tid, Guid _, string _, decimal _, DateOnly _, Guid? _, string? _, CancellationToken _) => new AccountsTransferResult(tid, pmId));
        gw.Setup(g => g.DeleteInvestmentTransferAsync(accountId, It.IsAny<Guid>(), Token)).ReturnsAsync(true);

        var svc = new BrokersService(brokerRepo, gw.Object, TimeProvider.System, holdingRepo);

        // List & Get (initializes Opening entry + Free part)
        (await svc.ListAsync(accountId, Token)).Data.Should().HaveCount(2);
        var detail = await svc.GetAsync(accountId, b1!.Id, userId, Token);
        detail.IsSuccess.Should().BeTrue();
        detail.Data!.Parts.Should().ContainSingle();
        var freePartId = detail.Data.Parts[0].Id;

        // Not found
        (await svc.GetAsync(accountId, Guid.NewGuid(), userId, Token)).IsFailure.Should().BeTrue();

        // UpdateBalance: negative fails, gain succeeds, loss succeeds
        (await svc.UpdateBalanceAsync(accountId, b1.Id, new UpdateBrokerBalanceInput(-10m), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.UpdateBalanceAsync(accountId, b1.Id, new UpdateBrokerBalanceInput(1200m, today, "Up"), userId, Token)).IsSuccess.Should().BeTrue();
        (await svc.UpdateBalanceAsync(accountId, b1.Id, new UpdateBrokerBalanceInput(1100m, today, "Down"), userId, Token)).IsSuccess.Should().BeTrue();

        // Transfers: validation, deposit, withdrawal, update, delete
        (await svc.CreateTransferAsync(accountId, b1.Id, new BrokerTransferInput("invalid", 100m, today), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.CreateTransferAsync(accountId, b1.Id, new BrokerTransferInput("deposit", 0m, today), userId, Token)).IsFailure.Should().BeTrue();

        var dep = await svc.CreateTransferAsync(accountId, b1.Id, new BrokerTransferInput("deposit", 300m, today, pmId, "Aporte"), userId, Token);
        dep.IsSuccess.Should().BeTrue();
        var depEntryId = dep.Data!.Entries.First(e => e.Kind == (int)BrokerEntryKind.Deposit).Id;

        var wdr = await svc.CreateTransferAsync(accountId, b1.Id, new BrokerTransferInput("withdrawal", 100m, today, pmId, "Resgate"), userId, Token);
        wdr.IsSuccess.Should().BeTrue();

        // Update transfer & not-found
        (await svc.UpdateTransferAsync(accountId, b1.Id, Guid.NewGuid(), new BrokerTransferInput("deposit", 350m, today), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.UpdateTransferAsync(accountId, b1.Id, depEntryId, new BrokerTransferInput("deposit", 350m, today, pmId, "Aporte 2"), userId, Token)).IsSuccess.Should().BeTrue();

        // Delete transfer & not-found
        (await svc.DeleteTransferAsync(accountId, b1.Id, Guid.NewGuid(), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.DeleteTransferAsync(accountId, b1.Id, depEntryId, userId, Token)).IsSuccess.Should().BeTrue();

        // Parts CRUD + targets + values + parts by subject
        (await svc.CreatePartAsync(accountId, b1.Id, new CreateBrokerPartInput(99, "Bad", null, 10m), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.CreatePartAsync(accountId, b1.Id, new CreateBrokerPartInput((int)BrokerPartKind.Subject, "BadSubj", null, 10m, 99, subjectId), userId, Token)).IsFailure.Should().BeTrue();

        var createdPart = await svc.CreatePartAsync(accountId, b1.Id,
            new CreateBrokerPartInput((int)BrokerPartKind.Subject, "Car", "#123456", 200m, (int)BrokerPartSubjectType.Asset, subjectId), userId, Token);
        createdPart.IsSuccess.Should().BeTrue();
        var partId = createdPart.Data!.Id;

        (await svc.UpdatePartAsync(accountId, b1.Id, Guid.NewGuid(), new UpdateBrokerPartInput("X"), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.UpdatePartAsync(accountId, b1.Id, partId, new UpdateBrokerPartInput("Car 2", "#654321", (int)BrokerPartKind.Subject, (int)BrokerPartSubjectType.Asset, subjectId), userId, Token)).IsSuccess.Should().BeTrue();

        // SavePartTargets: invalid sum, valid sum 100%, empty targets
        (await svc.SavePartTargetsAsync(accountId, b1.Id, partId,
            new SaveBrokerPartTargetsInput([new BrokerPartTargetItem("rf", "RF", 60m, 50m, "#111")]), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.SavePartTargetsAsync(accountId, b1.Id, partId,
            new SaveBrokerPartTargetsInput([
                new BrokerPartTargetItem("rf", "RF", 60m, 55m, "#111"),
                new BrokerPartTargetItem("rv", "RV", 40m, 45m, "#222")
            ]), userId, Token)).IsSuccess.Should().BeTrue();

        // ListPartsBySubject
        (await svc.ListPartsBySubjectAsync(accountId, 99, null, Token)).IsFailure.Should().BeTrue();
        (await svc.ListPartsBySubjectAsync(accountId, (int)BrokerPartSubjectType.Asset, subjectId, Token)).Data.Should().ContainSingle();

        // UpdatePartValues: mismatch fails, exact sum succeeds
        var currentDetail = await svc.GetAsync(accountId, b1.Id, userId, Token);
        var currentBalance = currentDetail.Data!.CurrentBalance;
        (await svc.UpdatePartValuesAsync(accountId, b1.Id,
            new UpdateBrokerPartValuesInput([new BrokerPartValueItem(freePartId, 1m), new BrokerPartValueItem(partId, 1m)]), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.UpdatePartValuesAsync(accountId, b1.Id,
            new UpdateBrokerPartValuesInput([new BrokerPartValueItem(freePartId, currentBalance - 250m), new BrokerPartValueItem(partId, 250m)]), userId, Token)).IsSuccess.Should().BeTrue();

        // Merge b2 into b1 (also test same-broker rejection)
        (await svc.MergeAsync(accountId, b2!.Id, new MergeBrokerInput(b2.Id), userId, Token)).IsFailure.Should().BeTrue();
        var merged = await svc.MergeAsync(accountId, b2.Id, new MergeBrokerInput(b1.Id), userId, Token);
        merged.IsSuccess.Should().BeTrue();

        // Delete part rolls balance into Free part
        (await svc.DeletePartAsync(accountId, b1.Id, Guid.NewGuid(), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.DeletePartAsync(accountId, b1.Id, partId, userId, Token)).IsSuccess.Should().BeTrue();

        // Forbidden check
        var deniedGw = new Mock<IAccountsGateway>();
        deniedGw.Setup(g => g.GetAccessAsync(accountId, Token)).ReturnsAsync(new PlanningAccess(false, false, false, Guid.Empty, "BRL", null));
        var deniedSvc = new BrokersService(brokerRepo, deniedGw.Object, TimeProvider.System, holdingRepo);
        (await deniedSvc.ListAsync(accountId, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.GetAsync(accountId, b1.Id, userId, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.UpdateBalanceAsync(accountId, b1.Id, new UpdateBrokerBalanceInput(10m), userId, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.CreateTransferAsync(accountId, b1.Id, new BrokerTransferInput("deposit", 10m, today), userId, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.ListPartsBySubjectAsync(accountId, null, null, Token)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task HoldingsService_CoversValidationAndErrorBranches()
    {
        var opts = new DbContextOptionsBuilder<AssetsContext>()
            .UseInMemoryDatabase($"assets-holdings-cov-{Guid.NewGuid():N}")
            .Options;
        await using var db = new AssetsContext(opts);
        var brokerRepo = new BrokerRepository(db);
        var holdingRepo = new HoldingRepository(db);

        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);

        var (_, broker) = Asset.Create(accountId, new AssetDetails("XP", AssetType.Investment, null, 1000m, today, null, AssetLiquidity.Daily, null, null, null, false, null, null, null, null), now);
        db.Assets.Add(broker!);
        await db.SaveChangesAsync(Token);

        var okGw = new Mock<IAccountsGateway>();
        okGw.Setup(g => g.GetAccessAsync(accountId, Token)).ReturnsAsync(new PlanningAccess(true, true, true, userId, "BRL", null));
        var svc = new HoldingsService(holdingRepo, brokerRepo, okGw.Object, TimeProvider.System);

        // Not-found broker/part/holding/trade
        (await svc.ListByBrokerAsync(accountId, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();
        (await svc.CreateHoldingAsync(accountId, Guid.NewGuid(), new CreateHoldingInput("AAPL", "Apple", "stocks", null, 10m, today, null), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.CreateHoldingAsync(accountId, broker!.Id, new CreateHoldingInput("AAPL", "Apple", "stocks", Guid.NewGuid(), 10m, today, null), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.CreateHoldingAsync(accountId, broker.Id, new CreateHoldingInput("", "Apple", "stocks", null, 10m, today, null), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.UpdateHoldingAsync(accountId, broker.Id, Guid.NewGuid(), new UpdateHoldingInput("AAPL", "Apple", "stocks", null, 10m, today), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.DeleteHoldingAsync(accountId, broker.Id, Guid.NewGuid(), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.AddTradeAsync(accountId, broker.Id, Guid.NewGuid(), new HoldingTradeInput(0, today, 1m, 10m), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.UpdateTradeAsync(accountId, broker.Id, Guid.NewGuid(), Guid.NewGuid(), new HoldingTradeInput(0, today, 1m, 10m), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.DeleteTradeAsync(accountId, broker.Id, Guid.NewGuid(), Guid.NewGuid(), userId, Token)).IsFailure.Should().BeTrue();

        // Create valid holding + invalid trade + valid trade + invalid update
        var created = await svc.CreateHoldingAsync(accountId, broker.Id,
            new CreateHoldingInput("IVVB11", "S&P 500", "safer-stocks", null, 300m, today, new HoldingTradeInput((int)HoldingTradeKind.Buy, today, 2m, 290m)), userId, Token);
        created.IsSuccess.Should().BeTrue();
        var hId = created.Data!.Id;

        (await svc.AddTradeAsync(accountId, broker.Id, hId, new HoldingTradeInput((int)HoldingTradeKind.Buy, today, -1m, 10m), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.UpdateTradeAsync(accountId, broker.Id, hId, Guid.NewGuid(), new HoldingTradeInput((int)HoldingTradeKind.Buy, today, 1m, 10m), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.DeleteTradeAsync(accountId, broker.Id, hId, Guid.NewGuid(), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.UpdateHoldingAsync(accountId, broker.Id, hId, new UpdateHoldingInput("IVVB11", "S&P", "safer-stocks", Guid.NewGuid(), 310m, today), userId, Token)).IsFailure.Should().BeTrue();

        // Exchange rates validation & upsert update
        (await svc.UpsertExchangeRateAsync(accountId, new UpsertExchangeRateInput("USD", -1m, today), userId, Token)).IsFailure.Should().BeTrue();
        (await svc.UpsertExchangeRateAsync(accountId, new UpsertExchangeRateInput("USD", 5.2m, today), userId, Token)).IsSuccess.Should().BeTrue();
        (await svc.UpsertExchangeRateAsync(accountId, new UpsertExchangeRateInput("USD", 5.4m, today), userId, Token)).IsSuccess.Should().BeTrue();
        (await svc.ListExchangeRatesAsync(accountId, Token)).Data.Should().ContainSingle();

        // Forbidden paths
        var deniedGw = new Mock<IAccountsGateway>();
        deniedGw.Setup(g => g.GetAccessAsync(accountId, Token)).ReturnsAsync(new PlanningAccess(false, false, false, Guid.Empty, "BRL", null));
        var deniedSvc = new HoldingsService(holdingRepo, brokerRepo, deniedGw.Object, TimeProvider.System);
        (await deniedSvc.ListByBrokerAsync(accountId, broker.Id, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.CreateHoldingAsync(accountId, broker.Id, new CreateHoldingInput("A", "A", "etf", null, 1m, today, null), userId, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.UpdateHoldingAsync(accountId, broker.Id, hId, new UpdateHoldingInput("A", "A", "etf", null, 1m, today), userId, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.DeleteHoldingAsync(accountId, broker.Id, hId, userId, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.AddTradeAsync(accountId, broker.Id, hId, new HoldingTradeInput(0, today, 1m, 1m), userId, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.UpdateTradeAsync(accountId, broker.Id, hId, Guid.NewGuid(), new HoldingTradeInput(0, today, 1m, 1m), userId, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.DeleteTradeAsync(accountId, broker.Id, hId, Guid.NewGuid(), userId, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.ListExchangeRatesAsync(accountId, Token)).IsFailure.Should().BeTrue();
        (await deniedSvc.UpsertExchangeRateAsync(accountId, new UpsertExchangeRateInput("USD", 5m, today), userId, Token)).IsFailure.Should().BeTrue();
    }

    private static HttpResponseMessage JsonResp(HttpStatusCode status, object payload)
        => new(status) { Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}
