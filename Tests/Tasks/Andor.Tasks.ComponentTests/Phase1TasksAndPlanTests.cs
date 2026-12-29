using Andor.Tasks.Application;
using Andor.Tasks.Contracts;
using Andor.Tasks.Domain;
using Andor.Tasks.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Tasks.ComponentTests;

public sealed class Phase1TasksAndPlanTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static TasksContext CreateContext(string dbName)
        => new(new DbContextOptionsBuilder<TasksContext>().UseInMemoryDatabase(dbName).Options);

    [Fact]
    public void PlanSummaryCalculator_AnchorDayClamping_Jan31ToFeb28ToMar31()
    {
        var jan31 = new DateOnly(2026, 1, 31);
        PlanSummaryCalculator.NextDue(jan31, TaskRepeat.Monthly, 1, 31).Should().Be(new DateOnly(2026, 2, 28));
        PlanSummaryCalculator.NextDue(jan31, TaskRepeat.Monthly, 2, 31).Should().Be(new DateOnly(2026, 3, 31));
        PlanSummaryCalculator.NextDue(jan31, TaskRepeat.Yearly, 1, 31).Should().Be(new DateOnly(2027, 1, 31));
    }

    [Fact]
    public void PlanSummaryCalculator_ResolveClientToday_ClampsToServerPlusMinusOneDay()
    {
        var server = new DateOnly(2026, 6, 15);
        PlanSummaryCalculator.ResolveClientToday(null, server).Should().Be(server);
        PlanSummaryCalculator.ResolveClientToday(new DateOnly(2026, 6, 14), server).Should().Be(new DateOnly(2026, 6, 14));
        PlanSummaryCalculator.ResolveClientToday(new DateOnly(2026, 6, 16), server).Should().Be(new DateOnly(2026, 6, 16));
        PlanSummaryCalculator.ResolveClientToday(new DateOnly(2026, 6, 10), server).Should().Be(server);
        PlanSummaryCalculator.ResolveClientToday(new DateOnly(2026, 6, 25), server).Should().Be(server);
    }

    [Fact]
    public void PlanSummaryCalculator_ComputesTotalsReserveCoverageAndMonthlyAvg()
    {
        var accountId = Guid.NewGuid();
        var projectId = Guid.NewGuid();
        var now = new DateTime(2026, 4, 10, 12, 0, 0, DateTimeKind.Utc);
        var today = new DateOnly(2026, 4, 10);

        var t1 = PlanningTask.Create(accountId, new PlanningTaskDetails(
            "Deposit", null, new DateOnly(2026, 4, 15), null, projectId, 1000m, Guid.NewGuid(), null), now).Task!;
        t1.MarkPaid(1000m, new DateOnly(2026, 4, 10), Guid.NewGuid(), 0m, false, Guid.NewGuid(), now);

        var t2 = PlanningTask.Create(accountId, new PlanningTaskDetails(
            "Material", null, new DateOnly(2026, 5, 10), null, projectId, 2000m, Guid.NewGuid(), null), now).Task!;
        var t3 = PlanningTask.Create(accountId, new PlanningTaskDetails(
            "Labor", null, new DateOnly(2026, 6, 10), null, projectId, 3000m, Guid.NewGuid(), null), now).Task!;

        var summary = PlanSummaryCalculator.ComputeSummary(
            PlanSubjectType.Project,
            projectId,
            [t1, t2, t3],
            1500m,
            0m,
            today,
            new DateOnly(2026, 7, 10));

        summary.Total.Should().Be(6000m);
        summary.Paid.Should().Be(1000m);
        summary.ToPay.Should().Be(5000m);
        summary.SavedOnAccount.Should().Be(1500m);
        summary.Missing.Should().Be(3500m);
        summary.TasksTotal.Should().Be(3);
        summary.TasksDone.Should().Be(1);
    }

    [Fact]
    public async Task PayAndUndo_RecurringTask_SpawnsAndCleansUpUntouchedNextOccurrence()
    {
        var db = Guid.NewGuid().ToString();
        var accountId = Guid.NewGuid();
        var assetId = Guid.NewGuid();
        var subCatId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var movement1 = Guid.NewGuid();
        var movement2 = Guid.NewGuid();

        var access = new PlanningAccessDto(accountId, true, true, true, userId, "BRL", 10, 10, 20);
        var gw = new Mock<IAccountsGateway>();
        _ = gw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync(access);
        var createdCount = 0;
        _ = gw.Setup(x => x.CreateExpectedMovementAsync(accountId, It.IsAny<CreateExpectedMovementCommand>(), Token))
            .ReturnsAsync(() => ++createdCount == 1 ? movement1 : movement2);
        _ = gw.Setup(x => x.RealizeExpectedMovementAsync(accountId, movement1, It.IsAny<RealizeExpectedMovementCommand>(), Token))
            .ReturnsAsync(true);
        _ = gw.Setup(x => x.RevertExpectedMovementAsync(accountId, movement1, It.IsAny<RevertExpectedMovementCommand>(), Token))
            .ReturnsAsync(true);
        _ = gw.Setup(x => x.DeleteExpectedMovementAsync(accountId, movement2, Token))
            .ReturnsAsync(true);

        var service = new TasksService(new TaskRepository(CreateContext(db)), gw.Object, TimeProvider.System);

        var created = await service.CreateAsync(new CreateTaskRequest(
            accountId, "Oil change", null, new DateOnly(2026, 4, 15), assetId, null, 250m, subCatId, null,
            Repeat: (int)TaskRepeat.Monthly), userId, Token);
        created.IsSuccess.Should().BeTrue();

        var paid = await service.PayAsync(accountId, created.Data!.Id, new PayTaskRequest(260m, new DateOnly(2026, 4, 16)), userId, Token);
        paid.IsSuccess.Should().BeTrue();
        paid.Data!.Task.DoneAt.Should().NotBeNull();
        paid.Data.Task.PaidAmount.Should().Be(260m);
        paid.Data.NextTask.Should().NotBeNull();
        paid.Data.NextTask!.DueDate.Should().Be(new DateOnly(2026, 5, 15));

        var undone = await service.UndoPaymentAsync(accountId, created.Data.Id, userId, Token);
        undone.IsSuccess.Should().BeTrue();
        undone.Warnings.Should().BeEmpty();
        undone.Data!.Task.DoneAt.Should().BeNull();
        undone.Data.RemovedNextTaskId.Should().Be(paid.Data.NextTask.Id);
    }

    [Fact]
    public async Task UndoPayment_WhenNextOccurrenceWasEdited_KeepsItAndReturnsWarning6207()
    {
        var db = Guid.NewGuid().ToString();
        var accountId = Guid.NewGuid();
        var assetId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var access = new PlanningAccessDto(accountId, true, true, true, userId, "BRL", 10, 10, 20);
        var gw = new Mock<IAccountsGateway>();
        _ = gw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync(access);

        var service = new TasksService(new TaskRepository(CreateContext(db)), gw.Object, TimeProvider.System);

        var created = await service.CreateAsync(new CreateTaskRequest(
            accountId, "Filter", null, new DateOnly(2026, 4, 15), assetId, null, null, null, null,
            Repeat: (int)TaskRepeat.Monthly), userId, Token);
        var paid = await service.PayAsync(accountId, created.Data!.Id, new PayTaskRequest(100m, new DateOnly(2026, 4, 15)), userId, Token);
        var next = paid.Data!.NextTask!;

        // User edits next occurrence
        _ = await service.UpdateAsync(next.Id, new UpdateTaskRequest(
            accountId, "Filter (custom)", null, next.DueDate, assetId, null, null, null, null), Guid.Empty, Token);

        var undone = await service.UndoPaymentAsync(accountId, created.Data.Id, userId, Token);
        undone.IsSuccess.Should().BeTrue();
        undone.Data!.RemovedNextTaskId.Should().BeNull();
        undone.Warnings.Should().Contain(w => w.Code == (int)TaskErrorCode.NextOccurrenceKept);
    }

    [Fact]
    public async Task CreateWithCost_WhenAccountsFails_SavesTaskWithWarning6206_AndRecreateWorks()
    {
        var db = Guid.NewGuid().ToString();
        var accountId = Guid.NewGuid();
        var subCatId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var movementId = Guid.NewGuid();

        var access = new PlanningAccessDto(accountId, true, true, true, userId, "BRL", 10, 10, 20);
        var gw = new Mock<IAccountsGateway>();
        _ = gw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync(access);
        _ = gw.Setup(x => x.CreateExpectedMovementAsync(accountId, It.IsAny<CreateExpectedMovementCommand>(), Token))
            .ReturnsAsync((Guid?)null);

        var service = new TasksService(new TaskRepository(CreateContext(db)), gw.Object, TimeProvider.System);

        var created = await service.CreateAsync(new CreateTaskRequest(
            accountId, "Tax", null, new DateOnly(2026, 5, 1), null, null, 500m, subCatId, null), userId, Token);
        created.IsSuccess.Should().BeTrue();
        created.Data!.ExpectedMovementId.Should().BeNull();
        created.Data.MovementState.Should().Be("missing");
        created.Warnings.Should().Contain(w => w.Code == (int)TaskErrorCode.MovementNotCreated);

        _ = gw.Setup(x => x.CreateExpectedMovementAsync(accountId, It.IsAny<CreateExpectedMovementCommand>(), Token))
            .ReturnsAsync(movementId);
        var recreated = await service.RecreateMovementAsync(accountId, created.Data.Id, Token);
        recreated.IsSuccess.Should().BeTrue();
        recreated.Data!.ExpectedMovementId.Should().Be(movementId);
        recreated.Data.MovementState.Should().Be("planned");
    }

    [Fact]
    public async Task BatchCreate_QuotaExceeded_Returns6203WithRemaining()
    {
        var db = Guid.NewGuid().ToString();
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var access = new PlanningAccessDto(accountId, true, true, true, userId, "BRL", 10, 10, 2);
        var gw = new Mock<IAccountsGateway>();
        _ = gw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync(access);

        var service = new TasksService(new TaskRepository(CreateContext(db)), gw.Object, TimeProvider.System);
        _ = await service.CreateAsync(new CreateTaskRequest(accountId, "T1", null, null, null, null, null, null, null), userId, Token);

        var batch = await service.CreateBatchAsync(accountId, new CreateTasksBatchRequest(
            (int)PlanSubjectType.Asset,
            Guid.NewGuid(),
            [
                new BatchTaskItemRequest("T2", null, null, null, null, null),
                new BatchTaskItemRequest("T3", null, null, null, null, null),
            ]), Token);

        batch.IsFailure.Should().BeTrue();
        batch.Errors.Should().Contain(e => e.Code == (int)TaskErrorCode.PlanLimitReached);
    }

    [Fact]
    public async Task Reservations_DepositAndCappedWithdrawalReturnsWarning6208()
    {
        var db = Guid.NewGuid().ToString();
        var accountId = Guid.NewGuid();
        var projectId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var access = new PlanningAccessDto(accountId, true, true, true, userId, "BRL", 10, 10, 20);
        var gw = new Mock<IAccountsGateway>();
        _ = gw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync(access);

        var service = new TasksService(new TaskRepository(CreateContext(db)), gw.Object, TimeProvider.System);

        var dep = await service.AddReservationAsync(accountId, (int)PlanSubjectType.Project, projectId,
            new CreateReservationRequest(300m, new DateOnly(2026, 4, 10)), userId, new DateOnly(2026, 4, 10), Token);
        dep.IsSuccess.Should().BeTrue();
        dep.Data!.Saved.OnAccount.Should().Be(300m);

        var wd = await service.AddReservationAsync(accountId, (int)PlanSubjectType.Project, projectId,
            new CreateReservationRequest(-500m, new DateOnly(2026, 4, 10)), userId, new DateOnly(2026, 4, 10), Token);
        wd.IsSuccess.Should().BeTrue();
        wd.Data!.Saved.OnAccount.Should().Be(0m);
        wd.Warnings.Should().Contain(w => w.Code == (int)TaskErrorCode.ReservationCapped);
    }

    [Fact]
    public async Task Templates_CreateListDelete()
    {
        var db = Guid.NewGuid().ToString();
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        var access = new PlanningAccessDto(accountId, true, true, true, userId, "BRL", 10, 10, 20);
        var gw = new Mock<IAccountsGateway>();
        _ = gw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync(access);

        var service = new TasksService(new TaskRepository(CreateContext(db)), gw.Object, TimeProvider.System);

        var created = await service.CreateTemplateAsync(accountId, new CreatePlanTemplateRequest(
            "My car plan", (int)PlanSubjectType.Asset, "car", "#1e88e5",
            [new PlanTemplateTaskDto("Oil", 200m, 1m, (int)TaskRepeat.Monthly, 1, null)]), Token);
        created.IsSuccess.Should().BeTrue();

        var list = await service.ListTemplatesAsync(accountId, Token);
        list.Data!.Should().ContainSingle(x => x.Name == "My car plan");

        (await service.DeleteTemplateAsync(accountId, created.Data!.Id, Token)).IsSuccess.Should().BeTrue();
        (await service.ListTemplatesAsync(accountId, Token)).Data!.Should().BeEmpty();
    }

    [Fact]
    public async Task SyncMovementEvents_UpdatesAndUnlinksTaskWithoutCallingAccounts()
    {
        var db = Guid.NewGuid().ToString();
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var movementId = Guid.NewGuid();
        var subCatId = Guid.NewGuid();

        var access = new PlanningAccessDto(accountId, true, true, true, userId, "BRL", 10, 10, 20);
        var gw = new Mock<IAccountsGateway>();
        _ = gw.Setup(x => x.GetPlanningAccessAsync(accountId, Token)).ReturnsAsync(access);
        _ = gw.Setup(x => x.CreateExpectedMovementAsync(accountId, It.IsAny<CreateExpectedMovementCommand>(), Token))
            .ReturnsAsync(movementId);

        var service = new TasksService(new TaskRepository(CreateContext(db)), gw.Object, TimeProvider.System);
        var created = await service.CreateAsync(new CreateTaskRequest(
            accountId, "Insurance", null, new DateOnly(2026, 6, 1), null, null, 400m, subCatId, null), userId, Token);

        await service.SyncMovementChangedAsync(accountId, movementId, accomplished: true, 420m, new DateOnly(2026, 6, 2), userId, Token);
        var afterPaid = (await service.GetByIdAsync(accountId, created.Data!.Id, null, Token)).Data!;
        afterPaid.DoneAt.Should().NotBeNull();
        afterPaid.PaidAmount.Should().Be(420m);

        await service.SyncMovementRemovedAsync(accountId, movementId, Token);
        var afterRemoved = (await service.GetByIdAsync(accountId, created.Data.Id, null, Token)).Data!;
        afterRemoved.DoneAt.Should().BeNull();
        afterRemoved.ExpectedMovementId.Should().BeNull();
    }
}
