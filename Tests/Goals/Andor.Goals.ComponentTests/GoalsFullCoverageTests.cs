using System.Net;
using System.Net.Http.Json;
using Andor.Foundation.Contracts.Results;
using Andor.Goals.Application;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;
using Andor.Goals.Infrastructure;
using Andor.Goals.RestApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Goals.ComponentTests;

public class GoalsFullCoverageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static GoalsContext CreateContext(string dbName)
        => new(new DbContextOptionsBuilder<GoalsContext>().UseInMemoryDatabase(dbName).Options);

    [Fact]
    public async Task GoalsService_FullLifecycle_AllKindsAndEdgeCases()
    {
        var db = Guid.NewGuid().ToString();
        var accountId = Guid.NewGuid();
        var fundingAssetId = Guid.NewGuid();
        var debtAssetId = Guid.NewGuid();
        var fullAccess = new PlanningAccessDto(accountId, true, true, true, Guid.NewGuid(), "BRL", 10, 10, 10);
        var viewOnly = new PlanningAccessDto(accountId, true, true, false, Guid.NewGuid(), "BRL", 10, 10, 10);

        var accountsGw = new Mock<IAccountsGateway>();
        var assetsGw = new Mock<IAssetsGateway>();

        _ = accountsGw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync(fullAccess);
        _ = accountsGw.Setup(x => x.GetCategoryLinksAsync(accountId, Token))
            .ReturnsAsync([
                new CategoryLinkSummaryDto(Guid.NewGuid(), fundingAssetId, null, 500m, 500m),
                new CategoryLinkSummaryDto(Guid.NewGuid(), debtAssetId, null, null, 800m),
            ]);
        _ = accountsGw.Setup(x => x.GetGoalMovementsAsync(accountId, It.IsAny<Guid>(), Token))
            .ReturnsAsync([new GoalMovementOutput(Guid.NewGuid(), "Deposit", 250m, new DateOnly(2026, 2, 1), Guid.NewGuid(), "Savings", 1)]);

        _ = assetsGw.Setup(x => x.GetAssetsBatchAsync(accountId, It.IsAny<IReadOnlyCollection<Guid>>(), Token))
            .ReturnsAsync(new Dictionary<Guid, AssetSnapshotDto>
            {
                [fundingAssetId] = new AssetSnapshotDto(fundingAssetId, "CDB", 1, 10_000m, 12_000m, null, false),
                [debtAssetId] = new AssetSnapshotDto(debtAssetId, "Mortgage", 2, 200_000m, 200_000m, 40_000m, false),
            });

        var service = new GoalsService(new GoalRepository(CreateContext(db)), accountsGw.Object, assetsGw.Object, TimeProvider.System);

        // Create 3 goals covering: FundingAssets, PayOffDebt, Movements-only
        var g1 = await service.CreateAsync(new CreateGoalRequest(accountId, "Emergency Fund", (int)GoalKind.Save, 20_000m, new DateOnly(2028, 1, 1), null, [fundingAssetId], "notes"), Token);
        g1.IsSuccess.Should().BeTrue();
        var g2 = await service.CreateAsync(new CreateGoalRequest(accountId, "Pay Mortgage", (int)GoalKind.PayOffDebt, 100_000m, new DateOnly(2029, 1, 1), debtAssetId, [], null), Token);
        g2.IsSuccess.Should().BeTrue();
        var g3 = await service.CreateAsync(new CreateGoalRequest(accountId, "Trip", (int)GoalKind.Project, 5_000m, new DateOnly(2027, 6, 1), null, [], null), Token);
        g3.IsSuccess.Should().BeTrue();

        // Invalid create
        (await service.CreateAsync(new CreateGoalRequest(accountId, "", (int)GoalKind.Project, -5m, null, null, [], null), Token)).IsFailure.Should().BeTrue();

        // List (covers all 3 ComputeCurrentAmountAsync branches + ComputePlannedMonthly)
        var list = await service.ListAsync(accountId, true, Token);
        list.IsSuccess.Should().BeTrue();
        list.Data!.Items.Should().HaveCount(3);

        // GetById for all 3 + not found
        (await service.GetByIdAsync(accountId, g1.Data!.Id, Token)).Data!.Goal.CurrentAmount.Should().Be(12_000m);
        (await service.GetByIdAsync(accountId, g2.Data!.Id, Token)).Data!.Goal.CurrentAmount.Should().Be(60_000m);
        (await service.GetByIdAsync(accountId, g3.Data!.Id, Token)).Data!.Goal.CurrentAmount.Should().Be(250m);
        (await service.GetByIdAsync(accountId, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();

        // Update + invalid + not found
        (await service.UpdateAsync(g1.Data.Id, new UpdateGoalRequest(accountId, "Emergency Fund 2", (int)GoalKind.Save, 25_000m, new DateOnly(2028, 6, 1), null, [fundingAssetId], "updated"), Token)).IsSuccess.Should().BeTrue();
        (await service.UpdateAsync(g1.Data.Id, new UpdateGoalRequest(accountId, "", (int)GoalKind.Save, -1m, null, null, [], null), Token)).IsFailure.Should().BeTrue();
        (await service.UpdateAsync(Guid.NewGuid(), new UpdateGoalRequest(accountId, "X", (int)GoalKind.Save, 100m, null, null, [], null), Token)).IsFailure.Should().BeTrue();

        // Complete + Reopen + not found
        (await service.CompleteAsync(accountId, g3.Data.Id, Token)).Data!.CompletedAt.Should().NotBeNull();
        (await service.CompleteAsync(accountId, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();
        (await service.ListAsync(accountId, false, Token)).Data!.Items.Should().HaveCount(2);
        (await service.ReopenAsync(accountId, g3.Data.Id, Token)).Data!.CompletedAt.Should().BeNull();
        (await service.ReopenAsync(accountId, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();

        // Batch + empty + Usage
        (await service.BatchLookupAsync(new GoalBatchLookupRequest(accountId, [g1.Data.Id, g2.Data.Id]), Token)).Data.Should().HaveCount(2);
        (await service.BatchLookupAsync(new GoalBatchLookupRequest(accountId, []), Token)).Data.Should().BeEmpty();
        (await service.GetUsageAsync(accountId, Token)).Data!.ActiveCount.Should().Be(3);

        // Delete + not found
        (await service.DeleteAsync(accountId, g3.Data.Id, Token)).IsSuccess.Should().BeTrue();
        (await service.DeleteAsync(accountId, g3.Data.Id, Token)).IsFailure.Should().BeTrue();

        // Forbidden paths
        _ = accountsGw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync((PlanningAccessDto?)null);
        (await service.ListAsync(accountId, true, Token)).IsFailure.Should().BeTrue();
        (await service.GetByIdAsync(accountId, g1.Data.Id, Token)).IsFailure.Should().BeTrue();
        (await service.BatchLookupAsync(new GoalBatchLookupRequest(accountId, [g1.Data.Id]), Token)).IsFailure.Should().BeTrue();
        (await service.GetUsageAsync(accountId, Token)).IsFailure.Should().BeTrue();

        _ = accountsGw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync(viewOnly);
        (await service.CreateAsync(new CreateGoalRequest(accountId, "A", 0, 100m, null, null, [], null), Token)).IsFailure.Should().BeTrue();
        (await service.UpdateAsync(g1.Data.Id, new UpdateGoalRequest(accountId, "A", 0, 100m, null, null, [], null), Token)).IsFailure.Should().BeTrue();
        (await service.CompleteAsync(accountId, g1.Data.Id, Token)).IsFailure.Should().BeTrue();
        (await service.ReopenAsync(accountId, g1.Data.Id, Token)).IsFailure.Should().BeTrue();
        (await service.DeleteAsync(accountId, g1.Data.Id, Token)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Gateways_CoverSuccessAndFailureResponses()
    {
        var accountId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var assetId = Guid.NewGuid();
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers.Authorization = "Bearer tok";
        var accessor = new HttpContextAccessor { HttpContext = httpContext };

        var okHandler = new StubHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("planning-access"))
            {
                return JsonResponse(new { data = new { isMember = true, canView = true, canEdit = true, billingOwnerId = Guid.NewGuid(), currency = "BRL", goalsMax = 5 } });
            }

            if (path.EndsWith("budget/links"))
            {
                return JsonResponse(new { data = new { links = new[] { new { subCategoryId = Guid.NewGuid(), assetId, goalId = (Guid?)null, plannedMonthlyAmount = 100m, subCategoryPlannedMonthly = 100m } } } });
            }

            if (path.Contains("goal-movements"))
            {
                return JsonResponse(new { data = new { totalAmount = 300m, movements = new[] { Movement("Dep", 1), Movement("Planned", 2) } } });
            }

            return JsonResponse(new { data = new[] { new { id = assetId, name = "A", type = 1, currentValue = 100m, estimatedValue = 100m, netValue = 100m, debtBalance = (decimal?)null, archived = false } } });
        });

        var client = new HttpClient(okHandler) { BaseAddress = new Uri("https://local/") };
        var accGw = new AccountsGateway(client, accessor);
        var astGw = new AssetsGateway(client, accessor);

        (await accGw.GetPlanningAccessAsync(accountId, Token))!.CanEdit.Should().BeTrue();
        (await accGw.GetCategoryLinksAsync(accountId, Token)).Should().ContainSingle();
        (await accGw.GetGoalMovementsAsync(accountId, goalId, Token)).Should().ContainSingle(m => m.Description == "Dep");
        (await astGw.GetAssetsBatchAsync(accountId, [], Token)).Should().BeEmpty();
        (await astGw.GetAssetsBatchAsync(accountId, [assetId], Token)).Should().ContainKey(assetId);

        var errClient = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway))) { BaseAddress = new Uri("https://local/") };
        var errAcc = new AccountsGateway(errClient, accessor);
        var errAst = new AssetsGateway(errClient, accessor);

        (await errAcc.GetPlanningAccessAsync(accountId, Token)).Should().BeNull();
        (await errAcc.GetCategoryLinksAsync(accountId, Token)).Should().BeEmpty();
        (await errAcc.GetGoalMovementsAsync(accountId, goalId, Token)).Should().BeEmpty();
        (await errAst.GetAssetsBatchAsync(accountId, [assetId], Token)).Should().BeEmpty();
    }

    [Fact]
    public async Task GoalsController_CoversAllEndpointsAndErrorStatusCodes()
    {
        var accountId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var svc = new Mock<IGoalsService>();

        _ = svc.Setup(x => x.ListAsync(accountId, true, Token))
            .ReturnsAsync(ApplicationResult<GoalsSummaryOutput>.Failure([new ErrorModel((int)GoalErrorCode.Forbidden, "no", "accountId")]));
        _ = svc.Setup(x => x.GetByIdAsync(accountId, goalId, Token))
            .ReturnsAsync(ApplicationResult<GoalDetailOutput>.Failure([new ErrorModel((int)GoalErrorCode.NotFound, "missing", "goalId")]));
        _ = svc.Setup(x => x.CreateAsync(It.IsAny<CreateGoalRequest>(), Token)).ReturnsAsync(ApplicationResult<GoalOutput>.Success(Data: null!));
        _ = svc.Setup(x => x.UpdateAsync(goalId, It.IsAny<UpdateGoalRequest>(), Token)).ReturnsAsync(ApplicationResult<GoalOutput>.Success(Data: null!));
        _ = svc.Setup(x => x.CompleteAsync(accountId, goalId, Token)).ReturnsAsync(ApplicationResult<GoalOutput>.Success(Data: null!));
        _ = svc.Setup(x => x.ReopenAsync(accountId, goalId, Token)).ReturnsAsync(ApplicationResult<GoalOutput>.Success(Data: null!));
        _ = svc.Setup(x => x.DeleteAsync(accountId, goalId, Token)).ReturnsAsync(ApplicationResult<object?>.Success(Data: null));
        _ = svc.Setup(x => x.BatchLookupAsync(It.IsAny<GoalBatchLookupRequest>(), Token))
            .ReturnsAsync(ApplicationResult<IReadOnlyCollection<GoalBatchItemOutput>>.Success(Data: []));
        _ = svc.Setup(x => x.GetUsageAsync(accountId, Token))
            .ReturnsAsync(ApplicationResult<GoalsUsageOutput>.Success(Data: new GoalsUsageOutput(accountId, 0, null)));

        var ctrl = new GoalsController(svc.Object);

        ((ObjectResult)await ctrl.ListAsync(accountId, true, Token)).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await ctrl.GetByIdAsync(accountId, goalId, Token)).Should().BeOfType<NotFoundObjectResult>();
        (await ctrl.CreateAsync(accountId, new CreateGoalRequest(accountId, "G", 0, 100m, null, null, [], null), Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.UpdateAsync(accountId, goalId, new UpdateGoalRequest(accountId, "G", 0, 100m, null, null, [], null), Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.CompleteAsync(accountId, goalId, Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.ReopenAsync(accountId, goalId, Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.DeleteAsync(accountId, goalId, Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.BatchLookupAsync(accountId, new GoalBatchLookupRequest(accountId, []), Token)).Should().BeOfType<OkObjectResult>();
        (await ctrl.GetUsageAsync(accountId, Token)).Should().BeOfType<OkObjectResult>();
    }

    private static object Movement(string description, int status) => new
    {
        id = Guid.NewGuid(), description, value = 300m, date = DateTime.UtcNow, subCategory = new { id = Guid.NewGuid(), name = "S" },
        type = new { key = 1, name = "In" }, status = new { key = status, name = "S" },
    };

    private static HttpResponseMessage JsonResponse(object body)
        => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(fn(request));
    }
}
