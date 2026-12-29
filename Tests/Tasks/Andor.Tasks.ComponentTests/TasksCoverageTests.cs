using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Andor.Foundation.Contracts.Results;
using Andor.Tasks.Application;
using Andor.Tasks.Contracts;
using Andor.Tasks.Domain;
using Andor.Tasks.Infrastructure;
using Andor.Tasks.RestApi;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Tasks.ComponentTests;

public sealed class TasksCoverageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AccountsGateway_AllMethods_CoverSuccessFailureAndException()
    {
        var accountId = Guid.NewGuid();
        var movementId = Guid.NewGuid();
        var subCatId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        accessor.HttpContext.Request.Headers.Authorization = "Bearer test-token";

        // 1. Success responses
        var okHandler = new StubHandler(req =>
        {
            var path = req.RequestUri!.PathAndQuery;
            if (path.Contains("planning-access"))
            {
                return JsonResp(HttpStatusCode.OK, new { data = new PlanningAccessDto(accountId, true, true, true, userId, "BRL", null, null, 20) });
            }
            if (path.Contains("expected-movement") && req.Method == HttpMethod.Post && !path.Contains("/realize") && !path.Contains("/revert"))
            {
                return JsonResp(HttpStatusCode.OK, new { data = new { movementId } });
            }
            if (path.Contains("movement-match"))
            {
                return JsonResp(HttpStatusCode.OK, new { data = new TaskMovementMatchOutput(movementId, "Match", 50m, DateOnly.FromDateTime(DateTime.UtcNow), userId) });
            }
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var gw = new AccountsGateway(new HttpClient(okHandler) { BaseAddress = new Uri("https://accounts.local/") }, accessor);

        (await gw.GetPlanningAccessAsync(accountId, Token))!.CanEdit.Should().BeTrue();
        (await gw.CreateExpectedMovementAsync(accountId, new CreateExpectedMovementCommand(subCatId, 50m, new DateOnly(2026, 6, 1), "Bill", null, null, null), Token)).Should().Be(movementId);
        (await gw.UpdateExpectedMovementAsync(accountId, movementId, new UpdateExpectedMovementCommand(subCatId, 60m, new DateOnly(2026, 6, 2), "Bill2", null, null, null), Token)).Should().BeTrue();
        (await gw.RealizeExpectedMovementAsync(accountId, movementId, new RealizeExpectedMovementCommand(60m, new DateOnly(2026, 6, 2), userId, null, null, null), Token)).Should().BeTrue();
        (await gw.RevertExpectedMovementAsync(accountId, movementId, new RevertExpectedMovementCommand(false, 50m, new DateOnly(2026, 6, 1)), Token)).Should().BeTrue();
        (await gw.DeleteExpectedMovementAsync(accountId, movementId, Token)).Should().BeTrue();
        (await gw.FindMatchingMovementAsync(accountId, 50m, new DateOnly(2026, 6, 1), subCatId, Token))!.MovementId.Should().Be(movementId);
        (await gw.MovementExistsAsync(accountId, movementId, Token)).Should().BeTrue();

        // 2. Non-success HTTP responses
        var failGw = new AccountsGateway(
            new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest))) { BaseAddress = new Uri("https://accounts.local/") },
            accessor);
        (await failGw.GetPlanningAccessAsync(accountId, Token)).Should().BeNull();
        (await failGw.CreateExpectedMovementAsync(accountId, new CreateExpectedMovementCommand(subCatId, 50m, new DateOnly(2026, 6, 1), "Bill", null, null, null), Token)).Should().BeNull();
        (await failGw.UpdateExpectedMovementAsync(accountId, movementId, new UpdateExpectedMovementCommand(subCatId, 60m, new DateOnly(2026, 6, 2), "Bill2", null, null, null), Token)).Should().BeFalse();
        (await failGw.RealizeExpectedMovementAsync(accountId, movementId, new RealizeExpectedMovementCommand(60m, new DateOnly(2026, 6, 2), userId, null, null, null), Token)).Should().BeFalse();
        (await failGw.RevertExpectedMovementAsync(accountId, movementId, new RevertExpectedMovementCommand(true, null, null), Token)).Should().BeFalse();
        (await failGw.DeleteExpectedMovementAsync(accountId, movementId, Token)).Should().BeFalse();
        (await failGw.FindMatchingMovementAsync(accountId, 50m, new DateOnly(2026, 6, 1), subCatId, Token)).Should().BeNull();
        (await failGw.MovementExistsAsync(accountId, movementId, Token)).Should().BeFalse();

        // 3. HttpRequestException paths
        var errGw = new AccountsGateway(
            new HttpClient(new StubHandler(_ => throw new HttpRequestException("down"))) { BaseAddress = new Uri("https://accounts.local/") },
            accessor);
        (await errGw.GetPlanningAccessAsync(accountId, Token)).Should().BeNull();
        (await errGw.CreateExpectedMovementAsync(accountId, new CreateExpectedMovementCommand(subCatId, 50m, new DateOnly(2026, 6, 1), "Bill", null, null, null), Token)).Should().BeNull();
        (await errGw.UpdateExpectedMovementAsync(accountId, movementId, new UpdateExpectedMovementCommand(subCatId, 60m, new DateOnly(2026, 6, 2), "Bill2", null, null, null), Token)).Should().BeFalse();
        (await errGw.RealizeExpectedMovementAsync(accountId, movementId, new RealizeExpectedMovementCommand(60m, new DateOnly(2026, 6, 2), userId, null, null, null), Token)).Should().BeFalse();
        (await errGw.RevertExpectedMovementAsync(accountId, movementId, new RevertExpectedMovementCommand(true, null, null), Token)).Should().BeFalse();
        (await errGw.DeleteExpectedMovementAsync(accountId, movementId, Token)).Should().BeFalse();
        (await errGw.FindMatchingMovementAsync(accountId, 50m, new DateOnly(2026, 6, 1), subCatId, Token)).Should().BeNull();
        (await errGw.MovementExistsAsync(accountId, movementId, Token)).Should().BeFalse();
    }

    [Fact]
    public async Task AssetsGateway_CoversSuccessNonSuccessNullAndExceptions()
    {
        var accountId = Guid.NewGuid();
        var assetId = Guid.NewGuid();
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        accessor.HttpContext.Request.Headers.Authorization = "Bearer token";

        var okGw = new AssetsGateway(
            new HttpClient(new StubHandler(_ => JsonResp(HttpStatusCode.OK, new
            {
                data = new[]
                {
                    new { subjectType = (int)PlanSubjectType.Asset, subjectId = assetId, value = 100m },
                    new { subjectType = (int)PlanSubjectType.Asset, subjectId = assetId, value = 50m }
                }
            }))) { BaseAddress = new Uri("https://assets.local/") },
            accessor);
        var totals = await okGw.GetLinkedPartTotalsBySubjectAsync(accountId, Token);
        totals[(PlanSubjectType.Asset, assetId)].Should().Be(150m);

        var nullGw = new AssetsGateway(
            new HttpClient(new StubHandler(_ => JsonResp(HttpStatusCode.OK, new { data = (object?)null }))) { BaseAddress = new Uri("https://assets.local/") },
            accessor);
        (await nullGw.GetLinkedPartTotalsBySubjectAsync(accountId, Token)).Should().BeEmpty();

        var failGw = new AssetsGateway(
            new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))) { BaseAddress = new Uri("https://assets.local/") },
            accessor);
        (await failGw.GetLinkedPartTotalsBySubjectAsync(accountId, Token)).Should().BeEmpty();

        var errGw = new AssetsGateway(
            new HttpClient(new StubHandler(_ => throw new HttpRequestException("down"))) { BaseAddress = new Uri("https://assets.local/") },
            accessor);
        (await errGw.GetLinkedPartTotalsBySubjectAsync(accountId, Token)).Should().BeEmpty();

        var timeoutGw = new AssetsGateway(
            new HttpClient(new StubHandler(_ => throw new TaskCanceledException("timeout"))) { BaseAddress = new Uri("https://assets.local/") },
            accessor);
        (await timeoutGw.GetLinkedPartTotalsBySubjectAsync(accountId, Token)).Should().BeEmpty();
    }

    [Fact]
    public async Task PlanController_And_TasksController_CoverEndpointsAndStatusCodes()
    {
        var accountId = Guid.NewGuid();
        var subjectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var templateId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var service = new Mock<ITasksService>();
        service.Setup(s => s.GetPlanSummariesAsync(accountId, 1, It.IsAny<IReadOnlyList<Guid>?>(), null, Token))
            .ReturnsAsync(ApplicationResult<IReadOnlyList<PlanSummaryOutput>>.Success(Data: []));
        service.Setup(s => s.GetPlanCalendarAsync(accountId, 12, null, Token))
            .ReturnsAsync(ApplicationResult<IReadOnlyList<PlanCalendarMonthOutput>>.Failure([new ErrorModel((int)TaskErrorCode.Forbidden, "no", "")]));
        service.Setup(s => s.AddReservationAsync(accountId, 1, subjectId, It.IsAny<CreateReservationRequest>(), userId, null, Token))
            .ReturnsAsync(ApplicationResult<PlanSummaryOutput>.Failure([new ErrorModel((int)TaskErrorCode.NotFound, "nf", "")]));
        service.Setup(s => s.ListTemplatesAsync(accountId, Token))
            .ReturnsAsync(ApplicationResult<IReadOnlyList<PlanTemplateOutput>>.Success(Data: []));
        service.Setup(s => s.CreateTemplateAsync(accountId, It.IsAny<CreatePlanTemplateRequest>(), Token))
            .ReturnsAsync(ApplicationResult<PlanTemplateOutput>.Success(Data: new PlanTemplateOutput(templateId, accountId, "T", 1, "k", "#fff", [], DateTime.UtcNow)));
        service.Setup(s => s.DeleteTemplateAsync(accountId, templateId, Token))
            .ReturnsAsync(ApplicationResult<object?>.Success(Data: null));

        var planCtrl = new PlanController(service.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())]))
                }
            }
        };

        (await planCtrl.GetSummariesAsync(accountId, 1, $"{subjectId},not-a-guid", null, Token)).Should().BeOfType<OkObjectResult>();
        var forbRes = await planCtrl.GetCalendarAsync(accountId, 12, null, Token) as ObjectResult;
        forbRes!.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await planCtrl.AddReservationAsync(accountId, 1, subjectId, new CreateReservationRequest(50m), null, Token)).Should().BeOfType<NotFoundObjectResult>();
        (await planCtrl.ListTemplatesAsync(accountId, Token)).Should().BeOfType<OkObjectResult>();
        (await planCtrl.CreateTemplateAsync(accountId, new CreatePlanTemplateRequest("T", 1, "k", "#fff", []), Token)).Should().BeOfType<OkObjectResult>();
        (await planCtrl.DeleteTemplateAsync(accountId, templateId, Token)).Should().BeOfType<NoContentResult>();

        // TasksController new endpoints + 403/404
        service.Setup(s => s.CreateBatchAsync(accountId, It.IsAny<CreateTasksBatchRequest>(), Token))
            .ReturnsAsync(ApplicationResult<CreateTasksBatchOutput>.Success(Data: new CreateTasksBatchOutput([], 10)));
        service.Setup(s => s.MatchMovementAsync(accountId, taskId, Token))
            .ReturnsAsync(ApplicationResult<TaskMovementMatchOutput?>.Success(Data: null));
        service.Setup(s => s.PayAsync(accountId, taskId, It.IsAny<PayTaskRequest>(), userId, Token))
            .ReturnsAsync(ApplicationResult<PayTaskOutput>.Failure([new ErrorModel((int)TaskErrorCode.Forbidden, "no", "")]));
        service.Setup(s => s.UndoPaymentAsync(accountId, taskId, userId, Token))
            .ReturnsAsync(ApplicationResult<UndoPaymentOutput>.Failure([new ErrorModel((int)TaskErrorCode.NotFound, "nf", "")]));
        service.Setup(s => s.RecreateMovementAsync(accountId, taskId, Token))
            .ReturnsAsync(ApplicationResult<PlanningTaskOutput>.Failure([new ErrorModel((int)TaskErrorCode.NotFound, "nf", "")]));

        var tasksCtrl = new TasksController(service.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", userId.ToString())]))
                }
            }
        };

        (await tasksCtrl.CreateBatchAsync(accountId, new CreateTasksBatchRequest(1, subjectId, []), Token)).Should().BeOfType<OkObjectResult>();
        (await tasksCtrl.MatchMovementAsync(accountId, taskId, Token)).Should().BeOfType<NoContentResult>();
        ((await tasksCtrl.PayAsync(accountId, taskId, new PayTaskRequest(10m, new DateOnly(2026, 6, 1)), Token)) as ObjectResult)!.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await tasksCtrl.UndoPaymentAsync(accountId, taskId, Token)).Should().BeOfType<NotFoundObjectResult>();
        (await tasksCtrl.RecreateMovementAsync(accountId, taskId, Token)).Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task TasksService_DeepBranchCoverage_WithInMemoryRepository()
    {
        var options = new DbContextOptionsBuilder<TasksContext>()
            .UseInMemoryDatabase($"tasks-cov-{Guid.NewGuid():N}")
            .Options;
        await using var db = new TasksContext(options);
        var repo = new TaskRepository(db);

        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var assetId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var subCatId = Guid.NewGuid();
        var existingMoveId = Guid.NewGuid();
        var createdMoveId = Guid.NewGuid();

        var gateway = new Mock<IAccountsGateway>();
        gateway.Setup(g => g.GetPlanningAccessAsync(accountId, Token))
            .ReturnsAsync(new PlanningAccessDto(accountId, true, true, true, userId, "BRL", null, null, 20));
        gateway.Setup(g => g.CreateExpectedMovementAsync(accountId, It.IsAny<CreateExpectedMovementCommand>(), Token))
            .ReturnsAsync(createdMoveId);
        gateway.Setup(g => g.UpdateExpectedMovementAsync(accountId, It.IsAny<Guid>(), It.IsAny<UpdateExpectedMovementCommand>(), Token))
            .ReturnsAsync(true);
        gateway.Setup(g => g.RealizeExpectedMovementAsync(accountId, It.IsAny<Guid>(), It.IsAny<RealizeExpectedMovementCommand>(), Token))
            .ReturnsAsync(true);
        gateway.Setup(g => g.RevertExpectedMovementAsync(accountId, It.IsAny<Guid>(), It.IsAny<RevertExpectedMovementCommand>(), Token))
            .ReturnsAsync(true);
        gateway.Setup(g => g.DeleteExpectedMovementAsync(accountId, It.IsAny<Guid>(), Token))
            .ReturnsAsync(true);
        gateway.Setup(g => g.FindMatchingMovementAsync(accountId, It.IsAny<decimal>(), It.IsAny<DateOnly>(), subCatId, Token))
            .ReturnsAsync(new TaskMovementMatchOutput(existingMoveId, "Match", 100m, new DateOnly(2026, 6, 10), userId));
        gateway.Setup(g => g.MovementExistsAsync(accountId, existingMoveId, Token)).ReturnsAsync(true);

        var assetsGw = new Mock<IAssetsGateway>();
        assetsGw.Setup(a => a.GetLinkedPartTotalsBySubjectAsync(accountId, Token))
            .ReturnsAsync(new Dictionary<(PlanSubjectType, Guid), decimal> { [(PlanSubjectType.Asset, assetId)] = 250m });

        var svc = new TasksService(repo, gateway.Object, TimeProvider.System, assetsGw.Object);

        // 1. Create already-paid task with cost & movement creation failure warning
        gateway.SetupSequence(g => g.CreateExpectedMovementAsync(accountId, It.IsAny<CreateExpectedMovementCommand>(), Token))
            .ReturnsAsync((Guid?)null)
            .ReturnsAsync(createdMoveId)
            .ReturnsAsync(createdMoveId)
            .ReturnsAsync(createdMoveId)
            .ReturnsAsync((Guid?)null);

        var paidWarn = await svc.CreateAsync(new CreateTaskRequest(
            accountId, "Paid fail", null, new DateOnly(2026, 6, 10), assetId, null, 100m, subCatId, null,
            Paid: new AlreadyPaidTaskInput(100m, new DateOnly(2026, 6, 10), userId)), userId, Token);
        paidWarn.IsSuccess.Should().BeTrue();
        paidWarn.Warnings.Should().NotBeEmpty();

        // Create already-paid task without cost
        var paidNoCost = await svc.CreateAsync(new CreateTaskRequest(
            accountId, "Paid no cost", null, new DateOnly(2026, 6, 10), assetId, null, null, null, null,
            Paid: new AlreadyPaidTaskInput(20m, new DateOnly(2026, 6, 10), userId)), userId, Token);
        paidNoCost.IsSuccess.Should().BeTrue();

        // 2. CreateBatchAsync: validation failures + plan limit + success with warning
        (await svc.CreateBatchAsync(accountId, new CreateTasksBatchRequest(1, assetId, []), Token)).IsFailure.Should().BeTrue();
        (await svc.CreateBatchAsync(accountId, new CreateTasksBatchRequest(99, assetId, [new BatchTaskItemRequest("A", null, null, null, null, null)]), Token)).IsFailure.Should().BeTrue();

        var batchOk = await svc.CreateBatchAsync(accountId, new CreateTasksBatchRequest(
            (int)PlanSubjectType.Asset, assetId,
            [
                new BatchTaskItemRequest("T1", null, new DateOnly(2026, 6, 15), 100m, subCatId, null, Repeat: (int)TaskRepeat.Monthly),
                new BatchTaskItemRequest("T2", null, new DateOnly(2026, 7, 15), 50m, subCatId, null)
            ]), Token);
        batchOk.IsSuccess.Should().BeTrue();
        var t1Id = batchOk.Data!.Items.First().Id;

        // 3. MatchMovementAsync: not found, no-cost, and match found
        (await svc.MatchMovementAsync(accountId, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();
        (await svc.MatchMovementAsync(accountId, paidNoCost.Data!.Id, Token)).Data.Should().BeNull();
        (await svc.MatchMovementAsync(accountId, t1Id, Token)).Data!.MovementId.Should().Be(existingMoveId);

        // 4. AddReservationAsync: invalid subject, deposit, over-withdrawal capped warning
        (await svc.AddReservationAsync(accountId, 99, Guid.Empty, new CreateReservationRequest(50m), userId, null, Token)).IsFailure.Should().BeTrue();
        (await svc.AddReservationAsync(accountId, (int)PlanSubjectType.Asset, assetId, new CreateReservationRequest(80m), userId, null, Token)).IsSuccess.Should().BeTrue();
        var capped = await svc.AddReservationAsync(accountId, (int)PlanSubjectType.Asset, assetId, new CreateReservationRequest(-500m), userId, null, Token);
        capped.Warnings.Should().NotBeEmpty();

        // Top up reserve again so PayAsync deducts from reserve
        await svc.AddReservationAsync(accountId, (int)PlanSubjectType.Asset, assetId, new CreateReservationRequest(60m), userId, null, Token);

        // 5. PayAsync: link existing movement, deduct reserve, create next occurrence
        var payRes = await svc.PayAsync(accountId, t1Id,
            new PayTaskRequest(100m, new DateOnly(2026, 6, 15), userId, ExistingMovementId: existingMoveId), userId, Token);
        payRes.IsSuccess.Should().BeTrue();
        payRes.Data!.NextTask.Should().NotBeNull();

        // Paying an already-done task is idempotent
        var payAgain = await svc.PayAsync(accountId, t1Id,
            new PayTaskRequest(100m, new DateOnly(2026, 6, 15), userId), userId, Token);
        payAgain.IsSuccess.Should().BeTrue();

        // 6. UpdateAsync on done task updates payment details & movement
        var updPaid = await svc.UpdateAsync(t1Id, new UpdateTaskRequest(
            accountId, "T1 updated", null, new DateOnly(2026, 6, 15), assetId, null, 100m, subCatId, null,
            PaidAmount: 105m, PaidOn: new DateOnly(2026, 6, 16)), Guid.Empty, Token);
        updPaid.IsSuccess.Should().BeTrue();

        // 7. UndoPaymentAsync: refunds reserve & keeps modified next occurrence (warning 6207)
        var undoRes = await svc.UndoPaymentAsync(accountId, t1Id, userId, Token);
        undoRes.IsSuccess.Should().BeTrue();
        undoRes.Warnings.Should().NotBeEmpty();

        // 8. CompleteAsync on task with cost delegates to PayAsync; ReopenAsync on paid task delegates to UndoPaymentAsync
        var compRes = await svc.CompleteAsync(accountId, t1Id, userId, Token);
        compRes.IsSuccess.Should().BeTrue();
        var reopenRes = await svc.ReopenAsync(accountId, t1Id, userId, Token);
        reopenRes.IsSuccess.Should().BeTrue();

        // 9. RecreateMovementAsync: no-cost fails, valid succeeds
        (await svc.RecreateMovementAsync(accountId, paidNoCost.Data!.Id, Token)).IsFailure.Should().BeTrue();
        gateway.Setup(g => g.CreateExpectedMovementAsync(accountId, It.IsAny<CreateExpectedMovementCommand>(), Token))
            .ReturnsAsync(createdMoveId);
        (await svc.RecreateMovementAsync(accountId, paidWarn.Data!.Id, Token)).IsSuccess.Should().BeTrue();

        // 10. Plan summaries & calendar
        var summaries = await svc.GetPlanSummariesAsync(accountId, null, null, null, Token);
        summaries.IsSuccess.Should().BeTrue();
        var calendar = await svc.GetPlanCalendarAsync(accountId, 6, null, Token);
        calendar.IsSuccess.Should().BeTrue();

        // 11. Templates CRUD + validation
        (await svc.CreateTemplateAsync(accountId, new CreatePlanTemplateRequest("", 1, "k", "#fff", []), Token)).IsFailure.Should().BeTrue();
        (await svc.CreateTemplateAsync(accountId, new CreatePlanTemplateRequest("Tpl", 99, "k", "#fff", []), Token)).IsFailure.Should().BeTrue();
        var tpl = await svc.CreateTemplateAsync(accountId, new CreatePlanTemplateRequest("Tpl", 1, "car", "#123456", []), Token);
        tpl.IsSuccess.Should().BeTrue();
        (await svc.ListTemplatesAsync(accountId, Token)).Data.Should().ContainSingle();
        (await svc.DeleteTemplateAsync(accountId, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();
        (await svc.DeleteTemplateAsync(accountId, tpl.Data!.Id, Token)).IsSuccess.Should().BeTrue();

        // 12. SyncMovementChangedAsync & SyncMovementRemovedAsync
        await svc.SyncMovementChangedAsync(accountId, createdMoveId, true, 99m, new DateOnly(2026, 6, 20), userId, Token);
        await svc.SyncMovementChangedAsync(accountId, createdMoveId, false, 99m, new DateOnly(2026, 6, 20), userId, Token);
        await svc.SyncMovementRemovedAsync(accountId, createdMoveId, Token);
        await svc.SyncMovementRemovedAsync(accountId, Guid.NewGuid(), Token);

        // 13. OnSubjectDeletedAsync (clears done tasks' subject link, removes open tasks & reservations)
        await svc.OnSubjectDeletedAsync(accountId, PlanSubjectType.Asset, assetId, Token);

        // 14. Goal task create + delete
        var goalTask = await svc.CreateAsync(new CreateTaskRequest(accountId, "Goal task", null, new DateOnly(2026, 8, 1), null, goalId, 30m, subCatId, null), userId, Token);
        goalTask.IsSuccess.Should().BeTrue();
        (await svc.DeleteAsync(accountId, goalTask.Data!.Id, Token)).IsSuccess.Should().BeTrue();
    }

    private static HttpResponseMessage JsonResp(HttpStatusCode status, object payload)
        => new(status) { Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}
