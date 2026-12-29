using System.Net;
using System.Net.Http.Json;
using Andor.Foundation.Contracts.Results;
using Andor.Tasks.Application;
using Andor.Tasks.Contracts;
using Andor.Tasks.Domain;
using Andor.Tasks.Infrastructure;
using Andor.Tasks.RestApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Tasks.ComponentTests;

public class TasksFullCoverageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static TasksContext CreateContext(string dbName)
        => new(new DbContextOptionsBuilder<TasksContext>().UseInMemoryDatabase(dbName).Options);

    [Fact]
    public async Task TasksService_FullLifecycle_FiltersExpectedMovementAndEdgeCases()
    {
        var db = Guid.NewGuid().ToString();
        var accountId = Guid.NewGuid();
        var assetId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var subCatId = Guid.NewGuid();
        var movementId = Guid.NewGuid();
        var fullAccess = new PlanningAccessDto(accountId, true, true, true, Guid.NewGuid(), "BRL", 10, 10, 20);
        var viewOnly = new PlanningAccessDto(accountId, true, true, false, Guid.NewGuid(), "BRL", 10, 10, 20);

        var accountsGw = new Mock<IAccountsGateway>();
        _ = accountsGw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync(fullAccess);
        _ = accountsGw.Setup(x => x.CreateExpectedMovementAsync(accountId, It.IsAny<CreateExpectedMovementCommand>(), Token))
            .ReturnsAsync(movementId);

        var userId = Guid.NewGuid();
        var service = new TasksService(new TaskRepository(CreateContext(db)), accountsGw.Object, TimeProvider.System);

        // Create with expected movement
        var t1 = await service.CreateAsync(new CreateTaskRequest(
            accountId, "Renew insurance", "note", new DateOnly(2026, 12, 31), assetId, null, 1200m, subCatId, null), userId, Token);
        t1.IsSuccess.Should().BeTrue();
        t1.Data!.ExpectedMovementId.Should().Be(movementId);

        // Create plain task, then update to attach expected movement
        var t2 = await service.CreateAsync(new CreateTaskRequest(
            accountId, "Research broker", null, null, null, goalId, null, null, null), userId, Token);
        t2.IsSuccess.Should().BeTrue();
        var updatedT2 = await service.UpdateAsync(t2.Data!.Id, new UpdateTaskRequest(
            accountId, "Research broker 2", "updated", new DateOnly(2026, 12, 20), null, goalId, 300m, subCatId, null), Guid.Empty, Token);
        updatedT2.IsSuccess.Should().BeTrue();
        updatedT2.Data!.ExpectedMovementId.Should().Be(movementId);

        // Invalid create / update + not found
        (await service.CreateAsync(new CreateTaskRequest(accountId, "  ", null, null, null, null, null, null, null), userId, Token)).IsFailure.Should().BeTrue();
        (await service.UpdateAsync(t1.Data.Id, new UpdateTaskRequest(accountId, "", null, null, null, null, null, null, null), Guid.Empty, Token)).IsFailure.Should().BeTrue();
        (await service.UpdateAsync(Guid.NewGuid(), new UpdateTaskRequest(accountId, "X", null, null, null, null, null, null, null), Guid.Empty, Token)).IsFailure.Should().BeTrue();

        // GetById + not found
        (await service.GetByIdAsync(accountId, t1.Data.Id, null, Token)).IsSuccess.Should().BeTrue();
        (await service.GetByIdAsync(accountId, Guid.NewGuid(), null, Token)).IsFailure.Should().BeTrue();

        // List with filters (all, open, done, assetId, goalId)
        (await service.ListAsync(accountId, null, null, null, null, Token)).Data!.Items.Should().HaveCount(2);
        (await service.ListAsync(accountId, "open", assetId, null, null, Token)).Data!.Items.Should().ContainSingle();
        (await service.ListAsync(accountId, "open", null, goalId, null, Token)).Data!.Items.Should().ContainSingle();

        // Complete + filter done + Reopen + not found
        (await service.CompleteAsync(accountId, t2.Data.Id, userId, Token)).Data!.DoneAt.Should().NotBeNull();
        (await service.CompleteAsync(accountId, Guid.NewGuid(), userId, Token)).IsFailure.Should().BeTrue();
        (await service.ListAsync(accountId, "done", null, null, null, Token)).Data!.Items.Should().ContainSingle();
        (await service.ReopenAsync(accountId, t2.Data.Id, userId, Token)).Data!.DoneAt.Should().BeNull();
        (await service.ReopenAsync(accountId, Guid.NewGuid(), userId, Token)).IsFailure.Should().BeTrue();

        // Usage + Delete + not found
        (await service.GetUsageAsync(accountId, Token)).Data!.OpenCount.Should().Be(2);
        (await service.DeleteAsync(accountId, t2.Data.Id, Token)).IsSuccess.Should().BeTrue();
        (await service.DeleteAsync(accountId, t2.Data.Id, Token)).IsFailure.Should().BeTrue();

        // Forbidden paths
        _ = accountsGw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync((PlanningAccessDto?)null);
        (await service.ListAsync(accountId, null, null, null, null, Token)).IsFailure.Should().BeTrue();
        (await service.GetByIdAsync(accountId, t1.Data.Id, null, Token)).IsFailure.Should().BeTrue();
        (await service.GetUsageAsync(accountId, Token)).IsFailure.Should().BeTrue();

        _ = accountsGw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync(viewOnly);
        (await service.CreateAsync(new CreateTaskRequest(accountId, "A", null, null, null, null, null, null, null), userId, Token)).IsFailure.Should().BeTrue();
        (await service.UpdateAsync(t1.Data.Id, new UpdateTaskRequest(accountId, "A", null, null, null, null, null, null, null), Guid.Empty, Token)).IsFailure.Should().BeTrue();
        (await service.CompleteAsync(accountId, t1.Data.Id, userId, Token)).IsFailure.Should().BeTrue();
        (await service.ReopenAsync(accountId, t1.Data.Id, userId, Token)).IsFailure.Should().BeTrue();
        (await service.DeleteAsync(accountId, t1.Data.Id, Token)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task LinkMovement_KeepsTheTaskOpen_AndOnlyTakesMovementsOfTheAccount()
    {
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var movementId = Guid.NewGuid();
        var accountsGw = new Mock<IAccountsGateway>();
        _ = accountsGw.Setup(x => x.GetPlanningAccessAsync(accountId, Token))
            .ReturnsAsync(new PlanningAccessDto(accountId, true, true, true, Guid.NewGuid(), "EUR", 10, 10, 20));
        _ = accountsGw.Setup(x => x.MovementExistsAsync(accountId, movementId, Token)).ReturnsAsync(true);
        var service = new TasksService(new TaskRepository(CreateContext(Guid.NewGuid().ToString())), accountsGw.Object, TimeProvider.System);
        var task = (await service.CreateAsync(new CreateTaskRequest(accountId, "Pay the water", null, null, null, null, null, null, null), userId, Token)).Data!;

        var linked = await service.LinkMovementAsync(accountId, task.Id, movementId, Token);
        linked.Data!.ExpectedMovementId.Should().Be(movementId);
        linked.Data.DoneAt.Should().BeNull();

        (await service.LinkMovementAsync(accountId, task.Id, Guid.NewGuid(), Token)).IsFailure.Should().BeTrue();
        (await service.GetByIdAsync(accountId, task.Id, null, Token)).Data!.ExpectedMovementId.Should().Be(movementId);
        (await service.LinkMovementAsync(accountId, Guid.NewGuid(), movementId, Token)).IsFailure.Should().BeTrue();

        (await service.LinkMovementAsync(accountId, task.Id, null, Token)).Data!.ExpectedMovementId.Should().BeNull();

        _ = accountsGw.Setup(x => x.GetPlanningAccessAsync(accountId, Token))
            .ReturnsAsync(new PlanningAccessDto(accountId, true, true, false, Guid.NewGuid(), "EUR", 10, 10, 20));
        (await service.LinkMovementAsync(accountId, task.Id, movementId, Token)).IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task AccountsGateway_CoversSuccessAndFailureResponses()
    {
        var accountId = Guid.NewGuid();
        var expectedMovementId = Guid.NewGuid();
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers.Authorization = "Bearer tok";
        var accessor = new HttpContextAccessor { HttpContext = httpContext };

        var okHandler = new StubHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("planning-access"))
            {
                return JsonResponse(new { data = new { isMember = true, canView = true, canEdit = true, billingOwnerId = Guid.NewGuid(), currency = "BRL", tasksMax = 20 } });
            }

            return JsonResponse(new { data = new { movementId = expectedMovementId } });
        });

        var client = new HttpClient(okHandler) { BaseAddress = new Uri("https://local/") };
        var gw = new AccountsGateway(client, accessor);

        (await gw.GetPlanningAccessAsync(accountId, Token))!.CanEdit.Should().BeTrue();
        (await gw.CreateExpectedMovementAsync(accountId,
            new CreateExpectedMovementCommand(Guid.NewGuid(), 100m, new DateOnly(2026, 6, 1), "Task", null, null, null), Token))
            .Should().Be(expectedMovementId);

        (await gw.MovementExistsAsync(accountId, expectedMovementId, Token)).Should().BeTrue();

        var errClient = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway))) { BaseAddress = new Uri("https://local/") };
        var errGw = new AccountsGateway(errClient, accessor);

        (await errGw.GetPlanningAccessAsync(accountId, Token)).Should().BeNull();
        (await errGw.MovementExistsAsync(accountId, expectedMovementId, Token)).Should().BeFalse();
        (await errGw.CreateExpectedMovementAsync(accountId,
            new CreateExpectedMovementCommand(Guid.NewGuid(), 100m, new DateOnly(2026, 6, 1), "Task", null, null, null), Token))
            .Should().BeNull();
    }

    [Fact]
    public async Task TasksController_CoversAllEndpointsAndErrorStatusCodes()
    {
        var accountId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var svc = new Mock<ITasksService>();

        _ = svc.Setup(x => x.ListAsync(accountId, null, null, null, null, Token))
            .ReturnsAsync(ApplicationResult<TasksSummaryOutput>.Failure([new ErrorModel((int)TaskErrorCode.Forbidden, "no", "accountId")]));
        _ = svc.Setup(x => x.GetByIdAsync(accountId, taskId, null, Token))
            .ReturnsAsync(ApplicationResult<PlanningTaskOutput>.Failure([new ErrorModel((int)TaskErrorCode.NotFound, "missing", "taskId")]));
        _ = svc.Setup(x => x.CreateAsync(It.IsAny<CreateTaskRequest>(), It.IsAny<Guid>(), Token)).ReturnsAsync(ApplicationResult<PlanningTaskOutput>.Success(Data: null!));
        _ = svc.Setup(x => x.UpdateAsync(taskId, It.IsAny<UpdateTaskRequest>(), It.IsAny<Guid>(), Token)).ReturnsAsync(ApplicationResult<PlanningTaskOutput>.Success(Data: null!));
        _ = svc.Setup(x => x.CompleteAsync(accountId, taskId, It.IsAny<Guid>(), Token)).ReturnsAsync(ApplicationResult<PlanningTaskOutput>.Success(Data: null!));
        _ = svc.Setup(x => x.LinkMovementAsync(accountId, taskId, null, Token)).ReturnsAsync(ApplicationResult<PlanningTaskOutput>.Success(Data: null!));
        _ = svc.Setup(x => x.ReopenAsync(accountId, taskId, It.IsAny<Guid>(), Token)).ReturnsAsync(ApplicationResult<PlanningTaskOutput>.Success(Data: null!));
        _ = svc.Setup(x => x.DeleteAsync(accountId, taskId, Token)).ReturnsAsync(ApplicationResult<object?>.Success(Data: null));
        _ = svc.Setup(x => x.GetUsageAsync(accountId, Token))
            .ReturnsAsync(ApplicationResult<TasksUsageOutput>.Success(Data: new TasksUsageOutput(accountId, 0, null)));

        var ctrl = new TasksController(svc.Object);

        ((ObjectResult)await ctrl.ListAsync(accountId, null, null, null, null, Token)).StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        (await ctrl.GetByIdAsync(accountId, taskId, null, Token)).Should().BeOfType<NotFoundObjectResult>();
        (await ctrl.CreateAsync(accountId, new CreateTaskRequest(accountId, "T", null, null, null, null, null, null, null), Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.UpdateAsync(accountId, taskId, new UpdateTaskRequest(accountId, "T", null, null, null, null, null, null, null), Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.CompleteAsync(accountId, taskId, Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.LinkMovementAsync(accountId, taskId, new LinkTaskMovementRequest(null), Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.ReopenAsync(accountId, taskId, Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.DeleteAsync(accountId, taskId, Token)).Should().BeOfType<NoContentResult>();
        (await ctrl.GetUsageAsync(accountId, Token)).Should().BeOfType<OkObjectResult>();
    }

    private static HttpResponseMessage JsonResponse(object body)
        => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(fn(request));
    }
}
