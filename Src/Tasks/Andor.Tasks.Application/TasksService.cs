using System.Text.Json;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Tasks.Contracts;
using Andor.Tasks.Domain;

namespace Andor.Tasks.Application;

public sealed class TasksService(
    ITaskRepository repository,
    IAccountsGateway accountsGateway,
    TimeProvider timeProvider,
    IAssetsGateway? assetsGateway = null) : ITasksService
{
    public async Task<ApplicationResult<TasksSummaryOutput>> ListAsync(
        Guid accountId,
        string? status,
        Guid? assetId,
        Guid? goalId,
        DateOnly? clientToday,
        CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<TasksSummaryOutput>();
        }

        var tasks = await repository.GetByAccountAsync(accountId, status, assetId, goalId, ct);
        var today = ResolveToday(clientToday);
        var items = tasks.Select(t => MapOutput(t, today)).ToList();

        var summary = new TasksSummaryOutput(
            OverdueCount: items.Count(x => x.Bucket == (int)TaskBucket.Overdue),
            Next30DaysCount: items.Count(x => x.Bucket == (int)TaskBucket.Next30Days),
            LaterCount: items.Count(x => x.Bucket == (int)TaskBucket.Later),
            DoneCount: items.Count(x => x.Bucket == (int)TaskBucket.Done),
            PlanLimit: access.TasksMax,
            Items: items);

        return ApplicationResult<TasksSummaryOutput>.Success(Data: summary);
    }

    public async Task<ApplicationResult<PlanningTaskOutput>> GetByIdAsync(Guid accountId, Guid taskId, DateOnly? clientToday, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<PlanningTaskOutput>();
        }

        var task = await repository.GetByIdAsync(accountId, taskId, ct);
        if (task is null)
        {
            return NotFound<PlanningTaskOutput>();
        }

        var today = ResolveToday(clientToday);
        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, today));
    }

    public async Task<ApplicationResult<PlanningTaskOutput>> CreateAsync(CreateTaskRequest request, Guid actorUserId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(request.AccountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<PlanningTaskOutput>();
        }

        if (!await CanBeResponsibleAsync(request.AccountId, request.ResponsibleUserId, actorUserId, ct))
        {
            return ResponsibleNotMember<PlanningTaskOutput>();
        }

        var openCount = await repository.CountOpenAsync(request.AccountId, ct);
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(utcNow);
        var details = new PlanningTaskDetails(
            request.Title,
            request.Note,
            request.DueDate,
            request.AssetId,
            request.GoalId,
            request.ExpectedAmount,
            request.ExpectedSubCategoryId,
            request.ExpectedPaymentMethodId,
            request.UnitAmount,
            request.Quantity ?? 1m,
            ParseRepeat(request.Repeat),
            request.RepeatUntil,
            request.ResponsibleUserId,
            MapReminder(request.Reminder),
            actorUserId);

        var (validation, task) = PlanningTask.Create(
            request.AccountId,
            details,
            utcNow,
            activeLimit: request.Paid is not null ? null : access.TasksMax,
            currentOpenCount: openCount);
        if (validation.IsFailure || task is null)
        {
            return MapValidationFailure<PlanningTaskOutput>(validation);
        }

        var warnings = new List<ErrorModel>();

        if (task.HasCost && task.ExpectedSubCategoryId.HasValue)
        {
            var isAlreadyPaid = request.Paid is not null;
            var movementAmount = isAlreadyPaid ? request.Paid!.Amount : task.ExpectedAmount!.Value;
            var movementDate = isAlreadyPaid ? request.Paid!.Date : (task.DueDate ?? today);
            var paidBy = isAlreadyPaid ? (request.Paid!.PaidByUserId ?? actorUserId) : (Guid?)null;

            var movementId = await accountsGateway.CreateExpectedMovementAsync(
                request.AccountId,
                new CreateExpectedMovementCommand(
                    task.ExpectedSubCategoryId.Value,
                    movementAmount,
                    movementDate,
                    task.Title,
                    task.ExpectedPaymentMethodId,
                    task.AssetId,
                    task.GoalId,
                    PlanningTaskId: task.Id,
                    Paid: isAlreadyPaid,
                    PaidByUserId: paidBy),
                ct);

            if (movementId.HasValue)
            {
                if (isAlreadyPaid)
                {
                    task.MarkPaid(movementAmount, movementDate, paidBy, 0m, false, movementId.Value, utcNow);
                }
                else
                {
                    task.AttachExpectedMovement(movementId.Value, utcNow);
                }
            }
            else
            {
                if (isAlreadyPaid)
                {
                    task.MarkPaid(movementAmount, movementDate, paidBy, 0m, false, null, utcNow);
                }

                warnings.Add(new ErrorModel(
                    (int)TaskErrorCode.MovementNotCreated,
                    "Task saved, but its planned movement could not be created. You can retry creating it.",
                    "expectedMovementId"));
            }
        }
        else if (request.Paid is not null)
        {
            task.MarkPaid(request.Paid.Amount, request.Paid.Date, request.Paid.PaidByUserId ?? actorUserId, 0m, false, null, utcNow);
        }

        await repository.AddAsync(task, ct);
        await repository.SaveChangesAsync(ct);

        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, today), Warnings: warnings);
    }

    public async Task<ApplicationResult<CreateTasksBatchOutput>> CreateBatchAsync(Guid accountId, CreateTasksBatchRequest request, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<CreateTasksBatchOutput>();
        }

        if (request.Tasks is null || request.Tasks.Count == 0 || request.Tasks.Count > 60)
        {
            return ApplicationResult<CreateTasksBatchOutput>.Failure(
                [new ErrorModel((int)TaskErrorCode.InvalidExpectedMovement, "Batch must contain between 1 and 60 tasks.", "tasks")]);
        }

        if (request.SubjectType is not ((int)PlanSubjectType.Asset or (int)PlanSubjectType.Project) || request.SubjectId == Guid.Empty)
        {
            return ApplicationResult<CreateTasksBatchOutput>.Failure(
                [new ErrorModel((int)TaskErrorCode.InvalidExpectedMovement, "Valid subjectType (1=asset, 2=project) and subjectId are required.", "subjectId")]);
        }

        foreach (var responsible in request.Tasks.Select(t => t.ResponsibleUserId).Distinct())
        {
            if (!await CanBeResponsibleAsync(accountId, responsible, Guid.Empty, ct))
            {
                return ResponsibleNotMember<CreateTasksBatchOutput>();
            }
        }

        var openCount = await repository.CountOpenAsync(accountId, ct);
        if (access.TasksMax.HasValue && openCount + request.Tasks.Count > access.TasksMax.Value)
        {
            var remaining = Math.Max(0, access.TasksMax.Value - openCount);
            return ApplicationResult<CreateTasksBatchOutput>.Failure(
                [new ErrorModel(
                    (int)TaskErrorCode.PlanLimitReached,
                    $"Open tasks limit ({access.TasksMax.Value}) reached. Remaining slots: {remaining}.",
                    "tasks.max")],
                Data: new CreateTasksBatchOutput([], remaining));
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(utcNow);
        var assetId = request.SubjectType == (int)PlanSubjectType.Asset ? request.SubjectId : (Guid?)null;
        var goalId = request.SubjectType == (int)PlanSubjectType.Project ? request.SubjectId : (Guid?)null;

        var created = new List<PlanningTask>();
        foreach (var item in request.Tasks)
        {
            var details = new PlanningTaskDetails(
                item.Title,
                item.Note,
                item.DueDate,
                assetId,
                goalId,
                item.ExpectedAmount,
                item.ExpectedSubCategoryId,
                item.ExpectedPaymentMethodId,
                item.UnitAmount,
                item.Quantity ?? 1m,
                ParseRepeat(item.Repeat),
                item.RepeatUntil,
                item.ResponsibleUserId);

            var (validation, task) = PlanningTask.Create(accountId, details, utcNow);
            if (validation.IsFailure || task is null)
            {
                return MapValidationFailure<CreateTasksBatchOutput>(validation);
            }

            created.Add(task);
        }

        var warnings = new List<ErrorModel>();
        foreach (var task in created)
        {
            if (task.HasCost && task.ExpectedSubCategoryId.HasValue)
            {
                var movementId = await accountsGateway.CreateExpectedMovementAsync(
                    accountId,
                    new CreateExpectedMovementCommand(
                        task.ExpectedSubCategoryId.Value,
                        task.ExpectedAmount!.Value,
                        task.DueDate ?? today,
                        task.Title,
                        task.ExpectedPaymentMethodId,
                        task.AssetId,
                        task.GoalId,
                        PlanningTaskId: task.Id),
                    ct);

                if (movementId.HasValue)
                {
                    task.AttachExpectedMovement(movementId.Value, utcNow);
                }
                else
                {
                    warnings.Add(new ErrorModel(
                        (int)TaskErrorCode.MovementNotCreated,
                        $"Task '{task.Title}' saved, but its planned movement could not be created.",
                        "expectedMovementId"));
                }
            }
        }

        await repository.AddRangeAsync(created, ct);
        await repository.SaveChangesAsync(ct);

        var remainingAfter = access.TasksMax.HasValue ? Math.Max(0, access.TasksMax.Value - (openCount + created.Count)) : (int?)null;
        return ApplicationResult<CreateTasksBatchOutput>.Success(
            Data: new CreateTasksBatchOutput(created.Select(t => MapOutput(t, today)).ToList(), remainingAfter),
            Warnings: warnings);
    }

    public async Task<ApplicationResult<PlanningTaskOutput>> UpdateAsync(Guid taskId, UpdateTaskRequest request, Guid actorUserId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(request.AccountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<PlanningTaskOutput>();
        }

        var task = await repository.GetByIdAsync(request.AccountId, taskId, ct);
        if (task is null)
        {
            return NotFound<PlanningTaskOutput>();
        }

        if (!TryApplyRowVersion(task, request.RowVersion))
        {
            return ConcurrencyConflict<PlanningTaskOutput>();
        }

        if (request.ResponsibleUserId != task.ResponsibleUserId
            && !await CanBeResponsibleAsync(request.AccountId, request.ResponsibleUserId, actorUserId, ct))
        {
            return ResponsibleNotMember<PlanningTaskOutput>();
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(utcNow);
        var details = new PlanningTaskDetails(
            request.Title,
            request.Note,
            request.DueDate,
            request.AssetId,
            request.GoalId,
            request.ExpectedAmount,
            request.ExpectedSubCategoryId,
            request.ExpectedPaymentMethodId,
            request.UnitAmount,
            request.Quantity ?? task.Quantity,
            ParseRepeat(request.Repeat),
            request.RepeatUntil,
            request.ResponsibleUserId,
            MapReminder(request.Reminder),
            actorUserId);

        var validation = task.Update(details, utcNow);
        if (validation.IsFailure)
        {
            return MapValidationFailure<PlanningTaskOutput>(validation);
        }

        if (task.DoneAt.HasValue && request.PaidAmount.HasValue && request.PaidOn.HasValue)
        {
            task.UpdatePaymentDetails(request.PaidAmount.Value, request.PaidOn.Value, utcNow);
        }

        var warnings = new List<ErrorModel>();

        if (task.HasCost && task.ExpectedSubCategoryId.HasValue)
        {
            if (task.ExpectedMovementId is null)
            {
                var movementDate = task.PaidOn ?? task.DueDate ?? today;
                var movementAmount = task.PaidAmount ?? task.ExpectedAmount!.Value;
                var movementId = await accountsGateway.CreateExpectedMovementAsync(
                    request.AccountId,
                    new CreateExpectedMovementCommand(
                        task.ExpectedSubCategoryId.Value,
                        movementAmount,
                        movementDate,
                        task.Title,
                        task.ExpectedPaymentMethodId,
                        task.AssetId,
                        task.GoalId,
                        PlanningTaskId: task.Id,
                        Paid: task.PaidOn.HasValue,
                        PaidByUserId: task.PaidByUserId),
                    ct);

                if (movementId.HasValue)
                {
                    task.AttachExpectedMovement(movementId.Value, utcNow);
                }
                else
                {
                    warnings.Add(new ErrorModel(
                        (int)TaskErrorCode.MovementNotCreated,
                        "Task saved, but its planned movement could not be created.",
                        "expectedMovementId"));
                }
            }
            else
            {
                var movementDate = task.PaidOn ?? task.DueDate ?? today;
                var movementAmount = task.PaidAmount ?? task.ExpectedAmount!.Value;
                await accountsGateway.UpdateExpectedMovementAsync(
                    request.AccountId,
                    task.ExpectedMovementId.Value,
                    new UpdateExpectedMovementCommand(
                        task.ExpectedSubCategoryId.Value,
                        movementAmount,
                        movementDate,
                        task.Title,
                        task.ExpectedPaymentMethodId,
                        task.AssetId,
                        task.GoalId),
                    ct);
            }
        }

        if (!await repository.TrySaveChangesAsync(ct))
        {
            return ConcurrencyConflict<PlanningTaskOutput>();
        }

        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, today), Warnings: warnings);
    }

    public async Task<ApplicationResult<PlanningTaskOutput>> LinkMovementAsync(Guid accountId, Guid taskId, Guid? movementId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<PlanningTaskOutput>();
        }

        var task = await repository.GetByIdAsync(accountId, taskId, ct);
        if (task is null)
        {
            return NotFound<PlanningTaskOutput>();
        }

        if (movementId is { } id && !await accountsGateway.MovementExistsAsync(accountId, id, ct))
        {
            return ApplicationResult<PlanningTaskOutput>.Failure(
                [new ErrorModel((int)TaskErrorCode.NotFound, "Movement not found.", "movementId")]);
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        task.LinkMovement(movementId, utcNow);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, DateOnly.FromDateTime(utcNow)));
    }

    public async Task<ApplicationResult<TaskMovementMatchOutput?>> MatchMovementAsync(Guid accountId, Guid taskId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<TaskMovementMatchOutput?>();
        }

        var task = await repository.GetByIdAsync(accountId, taskId, ct);
        if (task is null)
        {
            return NotFound<TaskMovementMatchOutput?>();
        }

        if (!task.HasCost || !task.ExpectedSubCategoryId.HasValue || !task.DueDate.HasValue)
        {
            return ApplicationResult<TaskMovementMatchOutput?>.Success(Data: null);
        }

        var match = await accountsGateway.FindMatchingMovementAsync(
            accountId,
            task.ExpectedAmount!.Value,
            task.DueDate.Value,
            task.ExpectedSubCategoryId.Value,
            ct);

        return ApplicationResult<TaskMovementMatchOutput?>.Success(Data: match);
    }

    public async Task<ApplicationResult<PayTaskOutput>> PayAsync(Guid accountId, Guid taskId, PayTaskRequest request, Guid actorUserId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<PayTaskOutput>();
        }

        var task = await repository.GetByIdAsync(accountId, taskId, ct);
        if (task is null)
        {
            return NotFound<PayTaskOutput>();
        }

        if (!TryApplyRowVersion(task, request.RowVersion))
        {
            return ConcurrencyConflict<PayTaskOutput>();
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(utcNow);

        if (task.DoneAt.HasValue)
        {
            return ApplicationResult<PayTaskOutput>.Success(Data: new PayTaskOutput(MapOutput(task, today)));
        }

        var paidBy = request.PaidByUserId ?? actorUserId;
        var warnings = new List<ErrorModel>();
        Guid? finalMovementId = task.ExpectedMovementId;
        var linkedExisting = false;

        if (request.ExistingMovementId is { } existingId && existingId != Guid.Empty)
        {
            if (task.ExpectedMovementId.HasValue && task.ExpectedMovementId.Value != existingId)
            {
                await accountsGateway.DeleteExpectedMovementAsync(accountId, task.ExpectedMovementId.Value, ct);
            }

            var linked = await accountsGateway.RealizeExpectedMovementAsync(
                accountId,
                existingId,
                new RealizeExpectedMovementCommand(request.Amount, request.Date, paidBy, task.Id, task.AssetId, task.GoalId),
                ct);
            finalMovementId = linked ? existingId : task.ExpectedMovementId;
            linkedExisting = linked;
        }
        else if (task.ExpectedMovementId.HasValue)
        {
            await accountsGateway.RealizeExpectedMovementAsync(
                accountId,
                task.ExpectedMovementId.Value,
                new RealizeExpectedMovementCommand(request.Amount, request.Date, paidBy, task.Id, task.AssetId, task.GoalId),
                ct);
        }
        else if (task.HasCost && task.ExpectedSubCategoryId.HasValue)
        {
            var movementId = await accountsGateway.CreateExpectedMovementAsync(
                accountId,
                new CreateExpectedMovementCommand(
                    task.ExpectedSubCategoryId.Value,
                    request.Amount,
                    request.Date,
                    task.Title,
                    task.ExpectedPaymentMethodId,
                    task.AssetId,
                    task.GoalId,
                    PlanningTaskId: task.Id,
                    Paid: true,
                    PaidByUserId: paidBy),
                ct);

            if (movementId.HasValue)
            {
                finalMovementId = movementId.Value;
            }
            else
            {
                warnings.Add(new ErrorModel(
                    (int)TaskErrorCode.MovementNotCreated,
                    "Task marked as paid, but its movement could not be created.",
                    "expectedMovementId"));
            }
        }

        // Deduct from money set aside for the task's subject (asset or project)
        var paidFromReserve = 0m;
        var subject = ResolveSubject(task);
        if (subject is { } subj && request.Amount > 0m)
        {
            var currentReserve = await repository.GetReservationBalanceAsync(accountId, subj.Type, subj.Id, ct);
            paidFromReserve = decimal.Round(Math.Min(Math.Max(0m, currentReserve), request.Amount), 2, MidpointRounding.AwayFromZero);
            if (paidFromReserve > 0m)
            {
                await repository.AddReservationAsync(
                    new PlanReservation(accountId, subj.Type, subj.Id, -paidFromReserve, request.Date, paidBy, task.Id, utcNow),
                    ct);
            }
        }

        task.MarkPaid(request.Amount, request.Date, paidBy, paidFromReserve, linkedExisting, finalMovementId, utcNow);

        var nextTask = await CreateNextOccurrenceAsync(task, today, utcNow, warnings, ct);

        if (!await repository.TrySaveChangesAsync(ct))
        {
            return ConcurrencyConflict<PayTaskOutput>();
        }

        return ApplicationResult<PayTaskOutput>.Success(
            Data: new PayTaskOutput(MapOutput(task, today), nextTask is null ? null : MapOutput(nextTask, today)),
            Warnings: warnings);
    }

    public async Task<ApplicationResult<UndoPaymentOutput>> UndoPaymentAsync(Guid accountId, Guid taskId, Guid actorUserId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<UndoPaymentOutput>();
        }

        var task = await repository.GetByIdAsync(accountId, taskId, ct);
        if (task is null)
        {
            return NotFound<UndoPaymentOutput>();
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(utcNow);
        var warnings = new List<ErrorModel>();

        var wasLinkedExisting = task.LinkedExistingMovement;
        var movementId = task.ExpectedMovementId;

        if (movementId.HasValue)
        {
            await accountsGateway.RevertExpectedMovementAsync(
                accountId,
                movementId.Value,
                new RevertExpectedMovementCommand(
                    UnlinkOnly: wasLinkedExisting,
                    ExpectedAmount: task.ExpectedAmount,
                    ExpectedDate: task.DueDate),
                ct);
        }

        var returnedReserve = task.UndoPayment(utcNow);
        if (returnedReserve > 0m && ResolveSubject(task) is { } subj)
        {
            await repository.AddReservationAsync(
                new PlanReservation(accountId, subj.Type, subj.Id, returnedReserve, today, actorUserId, task.Id, utcNow),
                ct);
        }

        var removedNextTaskId = await RemoveUntouchedNextOccurrenceAsync(task, warnings, ct);

        await repository.SaveChangesAsync(ct);
        return ApplicationResult<UndoPaymentOutput>.Success(
            Data: new UndoPaymentOutput(MapOutput(task, today), removedNextTaskId),
            Warnings: warnings);
    }

    public async Task<ApplicationResult<PlanningTaskOutput>> RecreateMovementAsync(Guid accountId, Guid taskId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<PlanningTaskOutput>();
        }

        var task = await repository.GetByIdAsync(accountId, taskId, ct);
        if (task is null)
        {
            return NotFound<PlanningTaskOutput>();
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(utcNow);

        if (!task.HasCost || !task.ExpectedSubCategoryId.HasValue)
        {
            return ApplicationResult<PlanningTaskOutput>.Failure(
                [new ErrorModel((int)TaskErrorCode.InvalidExpectedMovement, "Task does not have cost and subcategory to create a movement.", "expectedAmount")]);
        }

        var isPaid = task.PaidOn.HasValue;
        var movementId = await accountsGateway.CreateExpectedMovementAsync(
            accountId,
            new CreateExpectedMovementCommand(
                task.ExpectedSubCategoryId.Value,
                isPaid ? (task.PaidAmount ?? task.ExpectedAmount!.Value) : task.ExpectedAmount!.Value,
                isPaid ? task.PaidOn!.Value : (task.DueDate ?? today),
                task.Title,
                task.ExpectedPaymentMethodId,
                task.AssetId,
                task.GoalId,
                PlanningTaskId: task.Id,
                Paid: isPaid,
                PaidByUserId: task.PaidByUserId),
            ct);

        if (!movementId.HasValue)
        {
            return ApplicationResult<PlanningTaskOutput>.Failure(
                [new ErrorModel((int)TaskErrorCode.MovementNotCreated, "Could not create movement in Accounts right now. Please try again.", "expectedMovementId")]);
        }

        task.AttachExpectedMovement(movementId.Value, utcNow);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, today));
    }

    public async Task<ApplicationResult<PlanningTaskOutput>> CompleteAsync(Guid accountId, Guid taskId, Guid actorUserId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<PlanningTaskOutput>();
        }

        var task = await repository.GetByIdAsync(accountId, taskId, ct);
        if (task is null)
        {
            return NotFound<PlanningTaskOutput>();
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(utcNow);

        // Rule 3.2.6: complete on a task with cost = pay with planned amount and today's date
        if (task.HasCost)
        {
            var payResult = await PayAsync(
                accountId,
                taskId,
                new PayTaskRequest(task.ExpectedAmount!.Value, today, actorUserId),
                actorUserId,
                ct);
            return payResult.IsFailure
                ? ApplicationResult<PlanningTaskOutput>.Failure([.. payResult.Errors])
                : ApplicationResult<PlanningTaskOutput>.Success(Data: payResult.Data!.Task, Warnings: [.. payResult.Warnings]);
        }

        task.Complete(utcNow);
        var warnings = new List<ErrorModel>();
        await CreateNextOccurrenceAsync(task, today, utcNow, warnings, ct);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, today), Warnings: warnings);
    }

    public async Task<ApplicationResult<PlanningTaskOutput>> ReopenAsync(Guid accountId, Guid taskId, Guid actorUserId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<PlanningTaskOutput>();
        }

        var task = await repository.GetByIdAsync(accountId, taskId, ct);
        if (task is null)
        {
            return NotFound<PlanningTaskOutput>();
        }

        var openCount = await repository.CountOpenAsync(accountId, ct);
        if (task.DoneAt is not null && access.TasksMax.HasValue && openCount >= access.TasksMax.Value)
        {
            return ApplicationResult<PlanningTaskOutput>.Failure(
                [new ErrorModel((int)TaskErrorCode.PlanLimitReached, $"Open tasks limit ({access.TasksMax.Value}) reached for your current plan.", "tasks.max")]);
        }

        // Rule 3.2.6: reopen on a paid task = undo-payment
        if (task.PaidOn.HasValue || task.PaidAmount.HasValue)
        {
            var undoResult = await UndoPaymentAsync(accountId, taskId, actorUserId, ct);
            return undoResult.IsFailure
                ? ApplicationResult<PlanningTaskOutput>.Failure([.. undoResult.Errors])
                : ApplicationResult<PlanningTaskOutput>.Success(Data: undoResult.Data!.Task, Warnings: [.. undoResult.Warnings]);
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var validation = task.Reopen(utcNow, access.TasksMax, openCount);
        if (validation.IsFailure)
        {
            return MapValidationFailure<PlanningTaskOutput>(validation);
        }

        var warnings = new List<ErrorModel>();
        await RemoveUntouchedNextOccurrenceAsync(task, warnings, ct);
        await repository.SaveChangesAsync(ct);
        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, today), Warnings: warnings);
    }

    public async Task<ApplicationResult<object?>> DeleteAsync(Guid accountId, Guid taskId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<object?>();
        }

        var task = await repository.GetByIdAsync(accountId, taskId, ct);
        if (task is null)
        {
            return NotFound<object?>();
        }

        // Rule 3.2.5: delete open task's planned movement, or paid task's payment (unless it was a pre-existing movement)
        if (task.ExpectedMovementId.HasValue)
        {
            if (task.LinkedExistingMovement)
            {
                await accountsGateway.RevertExpectedMovementAsync(
                    accountId,
                    task.ExpectedMovementId.Value,
                    new RevertExpectedMovementCommand(UnlinkOnly: true, null, null),
                    ct);
            }
            else
            {
                await accountsGateway.DeleteExpectedMovementAsync(accountId, task.ExpectedMovementId.Value, ct);
            }
        }

        repository.Remove(task);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<object?>.Success(Data: null);
    }

    public async Task<ApplicationResult<TasksUsageOutput>> GetUsageAsync(Guid accountId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<TasksUsageOutput>();
        }

        var openCount = await repository.CountOpenAsync(accountId, ct);
        return ApplicationResult<TasksUsageOutput>.Success(Data: new TasksUsageOutput(accountId, openCount, access.TasksMax));
    }

    public async Task<ApplicationResult<IReadOnlyList<PlanSummaryOutput>>> GetPlanSummariesAsync(
        Guid accountId, int? subjectType, IReadOnlyList<Guid>? ids, DateOnly? clientToday, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<IReadOnlyList<PlanSummaryOutput>>();
        }

        var today = ResolveToday(clientToday);
        var allTasks = await repository.GetAllByAccountAsync(accountId, ct);
        var reserves = await repository.GetReservationBalancesAsync(accountId, ct);

        var subjects = new HashSet<(PlanSubjectType Type, Guid Id)>();
        if (subjectType is ((int)PlanSubjectType.Asset or (int)PlanSubjectType.Project) && ids is { Count: > 0 })
        {
            var st = (PlanSubjectType)subjectType.Value;
            foreach (var id in ids.Where(x => x != Guid.Empty))
            {
                subjects.Add((st, id));
            }
        }
        else
        {
            foreach (var t in allTasks)
            {
                if (ResolveSubject(t) is { } s && (!subjectType.HasValue || (int)s.Type == subjectType.Value))
                {
                    subjects.Add(s);
                }
            }

            foreach (var key in reserves.Keys)
            {
                if (!subjectType.HasValue || (int)key.SubjectType == subjectType.Value)
                {
                    subjects.Add(key);
                }
            }
        }

        var linkedParts = assetsGateway is not null
            ? await assetsGateway.GetLinkedPartTotalsBySubjectAsync(accountId, ct)
            : new Dictionary<(PlanSubjectType SubjectType, Guid SubjectId), decimal>();

        var projectIds = subjects.Where(s => s.Type == PlanSubjectType.Project).Select(s => s.Id).ToList();
        var paidOutsideTasks = projectIds
            .Zip(await Task.WhenAll(projectIds.Select(id => GetPaidOutsideTasksAsync(accountId, id, allTasks, ct))))
            .ToDictionary(x => x.First, x => x.Second);

        var results = new List<PlanSummaryOutput>(subjects.Count);
        foreach (var (type, id) in subjects)
        {
            var subjectTasks = allTasks.Where(t => BelongsToSubject(t, type, id)).ToList();
            var reserve = reserves.GetValueOrDefault((type, id), 0m);
            var linkedValue = linkedParts.GetValueOrDefault((type, id), 0m);
            var calc = PlanSummaryCalculator.ComputeSummary(type, id, subjectTasks, reserve, linkedPartsValue: linkedValue, today, projectEnd: null,
                paidOutsideTasks: type == PlanSubjectType.Project ? paidOutsideTasks[id] ?? 0m : 0m);
            var movementsUnavailable = type == PlanSubjectType.Project && paidOutsideTasks[id] is null;
            results.Add(MapPlanSummary(calc, movementsUnavailable));
        }

        return ApplicationResult<IReadOnlyList<PlanSummaryOutput>>.Success(Data: results);
    }

    public async Task<ApplicationResult<IReadOnlyList<PlanCalendarMonthOutput>>> GetPlanCalendarAsync(
        Guid accountId, int months, DateOnly? clientToday, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<IReadOnlyList<PlanCalendarMonthOutput>>();
        }

        var count = Math.Clamp(months <= 0 ? 12 : months, 1, 24);
        var today = ResolveToday(clientToday);
        var allTasks = await repository.GetAllByAccountAsync(accountId, ct);

        var monthKeys = new List<string>(count);
        var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
        for (var k = 0; k < count; k += 1)
        {
            var m = PlanSummaryCalculator.AddMonthsClamped(firstOfMonth, k, 1);
            monthKeys.Add($"{m.Year:D4}-{m.Month:D2}");
        }

        var assetTotals = new decimal[count];
        var projectTotals = new decimal[count];
        var horizon = PlanSummaryCalculator.AddMonthsClamped(today, count);

        var grouped = allTasks
            .Select(t => (Task: t, Subject: ResolveSubject(t)))
            .Where(x => x.Subject.HasValue)
            .GroupBy(x => x.Subject!.Value);

        foreach (var group in grouped)
        {
            var occs = PlanSummaryCalculator.GetScopeOccurrences(group.Key.Type, group.Select(x => x.Task).ToList(), today, projectEnd: null);
            foreach (var o in occs)
            {
                if (o.Date >= horizon)
                {
                    continue;
                }

                var key = $"{o.Date.Year:D4}-{o.Date.Month:D2}";
                var idx = monthKeys.IndexOf(key);
                if (idx < 0)
                {
                    // Overdue bills go into the first bar
                    idx = 0;
                }

                if (group.Key.Type == PlanSubjectType.Asset)
                {
                    assetTotals[idx] = decimal.Round(assetTotals[idx] + o.Value, 2, MidpointRounding.AwayFromZero);
                }
                else
                {
                    projectTotals[idx] = decimal.Round(projectTotals[idx] + o.Value, 2, MidpointRounding.AwayFromZero);
                }
            }
        }

        var output = monthKeys
            .Select((m, i) => new PlanCalendarMonthOutput(m, assetTotals[i], projectTotals[i]))
            .ToList();

        return ApplicationResult<IReadOnlyList<PlanCalendarMonthOutput>>.Success(Data: output);
    }

    public async Task<ApplicationResult<PlanSummaryOutput>> AddReservationAsync(
        Guid accountId, int subjectType, Guid subjectId, CreateReservationRequest request, Guid actorUserId, DateOnly? clientToday, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<PlanSummaryOutput>();
        }

        if (subjectType is not ((int)PlanSubjectType.Asset or (int)PlanSubjectType.Project) || subjectId == Guid.Empty)
        {
            return ApplicationResult<PlanSummaryOutput>.Failure(
                [new ErrorModel((int)TaskErrorCode.InvalidExpectedMovement, "Valid subjectType and subjectId are required.", "subjectId")]);
        }

        var st = (PlanSubjectType)subjectType;
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var today = ResolveToday(clientToday);
        var current = await repository.GetReservationBalanceAsync(accountId, st, subjectId, ct);
        var warnings = new List<ErrorModel>();

        var effectiveAmount = decimal.Round(request.Amount, 2, MidpointRounding.AwayFromZero);
        if (effectiveAmount < 0m && Math.Abs(effectiveAmount) > current)
        {
            effectiveAmount = -Math.Max(0m, current);
            warnings.Add(new ErrorModel(
                (int)TaskErrorCode.ReservationCapped,
                "Withdrew only what was available in the reserve.",
                "amount"));
        }

        if (effectiveAmount != 0m)
        {
            await repository.AddReservationAsync(
                new PlanReservation(accountId, st, subjectId, effectiveAmount, request.Date ?? today, actorUserId, taskId: null, utcNow),
                ct);
            await repository.SaveChangesAsync(ct);
        }

        var allTasks = await repository.GetAllByAccountAsync(accountId, ct);
        var subjectTasks = allTasks.Where(t => BelongsToSubject(t, st, subjectId)).ToList();
        var updatedBalance = Math.Max(0m, current + effectiveAmount);
        var linkedParts = assetsGateway is not null
            ? await assetsGateway.GetLinkedPartTotalsBySubjectAsync(accountId, ct)
            : new Dictionary<(PlanSubjectType SubjectType, Guid SubjectId), decimal>();
        var linkedValue = linkedParts.GetValueOrDefault((st, subjectId), 0m);
        var paidOutsideTasks = st == PlanSubjectType.Project
            ? await GetPaidOutsideTasksAsync(accountId, subjectId, allTasks, ct)
            : 0m;
        var calc = PlanSummaryCalculator.ComputeSummary(st, subjectId, subjectTasks, updatedBalance, linkedPartsValue: linkedValue, today, projectEnd: null, paidOutsideTasks ?? 0m);

        return ApplicationResult<PlanSummaryOutput>.Success(
            Data: MapPlanSummary(calc, movementsUnavailable: paidOutsideTasks is null), Warnings: warnings);
    }

    public async Task<ApplicationResult<IReadOnlyList<PlanTemplateOutput>>> ListTemplatesAsync(Guid accountId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<IReadOnlyList<PlanTemplateOutput>>();
        }

        var templates = await repository.GetTemplatesAsync(accountId, ct);
        return ApplicationResult<IReadOnlyList<PlanTemplateOutput>>.Success(Data: templates.Select(MapTemplate).ToList());
    }

    public async Task<ApplicationResult<PlanTemplateOutput>> CreateTemplateAsync(Guid accountId, CreatePlanTemplateRequest request, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<PlanTemplateOutput>();
        }

        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 120)
        {
            return ApplicationResult<PlanTemplateOutput>.Failure(
                [new ErrorModel((int)TaskErrorCode.InvalidTitle, "Template name is required and must be at most 120 characters.", "name")]);
        }

        if (request.Kind is not ((int)PlanSubjectType.Asset or (int)PlanSubjectType.Project))
        {
            return ApplicationResult<PlanTemplateOutput>.Failure(
                [new ErrorModel((int)TaskErrorCode.InvalidExpectedMovement, "Template kind must be 1 (asset) or 2 (project).", "kind")]);
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var json = JsonSerializer.Serialize(request.Tasks ?? []);
        var template = new PlanTemplate(
            accountId,
            request.Name,
            (PlanSubjectType)request.Kind,
            request.TemplateKey ?? "blank",
            request.Color ?? "#1e88e5",
            json,
            utcNow);

        await repository.AddTemplateAsync(template, ct);
        await repository.SaveChangesAsync(ct);

        return ApplicationResult<PlanTemplateOutput>.Success(Data: MapTemplate(template));
    }

    public async Task<ApplicationResult<object?>> DeleteTemplateAsync(Guid accountId, Guid templateId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<object?>();
        }

        var template = await repository.GetTemplateByIdAsync(accountId, templateId, ct);
        if (template is null)
        {
            return NotFound<object?>();
        }

        repository.RemoveTemplate(template);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<object?>.Success(Data: null);
    }

    public async Task SyncMovementChangedAsync(
        Guid accountId, Guid movementId, bool accomplished, decimal amount, DateOnly date, Guid actorUserId, CancellationToken ct)
    {
        var task = await repository.GetByExpectedMovementIdAsync(accountId, movementId, ct);
        if (task is null)
        {
            return;
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        if (accomplished && !task.DoneAt.HasValue)
        {
            task.MarkPaid(amount, date, actorUserId, paidFromReserve: 0m, task.LinkedExistingMovement, movementId, utcNow);
        }
        else if (!accomplished && task.DoneAt.HasValue)
        {
            task.UndoPayment(utcNow);
        }

        task.SyncFromMovementChanged(amount, date, utcNow);
        await repository.SaveChangesAsync(ct);
    }

    public async Task SyncMovementRemovedAsync(Guid accountId, Guid movementId, CancellationToken ct)
    {
        var task = await repository.GetByExpectedMovementIdAsync(accountId, movementId, ct);
        if (task is null)
        {
            return;
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        task.SyncFromMovementRemoved(utcNow);
        await repository.SaveChangesAsync(ct);
    }

    public async Task OnMemberRemovedAsync(Guid accountId, Guid userId, CancellationToken ct)
    {
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var task in await repository.GetByMemberAsync(accountId, userId, ct))
        {
            task.RemoveMember(userId, utcNow);
        }

        await repository.SaveChangesAsync(ct);
    }

    public async Task OnSubjectDeletedAsync(Guid accountId, PlanSubjectType subjectType, Guid subjectId, CancellationToken ct)
    {
        var tasks = subjectType == PlanSubjectType.Asset
            ? await repository.GetByAccountAsync(accountId, status: null, assetId: subjectId, goalId: null, ct)
            : await repository.GetByAccountAsync(accountId, status: null, assetId: null, goalId: subjectId, ct);

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var task in tasks)
        {
            if (task.DoneAt.HasValue)
            {
                // Paid/done tasks stay as loose records; clear the deleted subject reference.
                task.ClearSubjectLink(subjectType, subjectId, utcNow);
            }
            else
            {
                if (task.ExpectedMovementId.HasValue)
                {
                    try
                    {
                        await accountsGateway.DeleteExpectedMovementAsync(accountId, task.ExpectedMovementId.Value, ct);
                    }
                    catch
                    {
                        // Best-effort cleanup of planned movement.
                    }
                }

                repository.Remove(task);
            }
        }

        await repository.RemoveReservationsBySubjectAsync(accountId, subjectType, subjectId, ct);
        await repository.SaveChangesAsync(ct);
    }

    /// <summary>The next task of a repeating one, with its planned movement when it costs money; null when there is none to create.</summary>
    private async Task<PlanningTask?> CreateNextOccurrenceAsync(
        PlanningTask task, DateOnly today, DateTime utcNow, List<ErrorModel> warnings, CancellationToken ct)
    {
        if (await repository.GetNextOccurrenceAsync(task.AccountId, task.Id, ct) is not null
            || task.TryCreateNextOccurrence(projectEnd: null, utcNow) is not { } next)
        {
            return null;
        }

        if (next.HasCost && next.ExpectedSubCategoryId.HasValue)
        {
            var movementId = await accountsGateway.CreateExpectedMovementAsync(
                next.AccountId,
                new CreateExpectedMovementCommand(
                    next.ExpectedSubCategoryId.Value,
                    next.ExpectedAmount!.Value,
                    next.DueDate ?? today,
                    next.Title,
                    next.ExpectedPaymentMethodId,
                    next.AssetId,
                    next.GoalId,
                    PlanningTaskId: next.Id),
                ct);

            if (movementId.HasValue)
            {
                next.AttachExpectedMovement(movementId.Value, utcNow);
            }
            else
            {
                warnings.Add(new ErrorModel(
                    (int)TaskErrorCode.MovementNotCreated,
                    "Next occurrence created, but its planned movement could not be created.",
                    "expectedMovementId"));
            }
        }

        await repository.AddAsync(next, ct);
        return next;
    }

    /// <summary>Reopening a repeating task removes its next occurrence only when nobody touched it; otherwise warns (6207).</summary>
    private async Task<Guid?> RemoveUntouchedNextOccurrenceAsync(PlanningTask task, List<ErrorModel> warnings, CancellationToken ct)
    {
        if (await repository.GetNextOccurrenceAsync(task.AccountId, task.Id, ct) is not { } next)
        {
            return null;
        }

        if (!next.IsUntouchedOccurrenceOf(task))
        {
            warnings.Add(new ErrorModel(
                (int)TaskErrorCode.NextOccurrenceKept,
                "The next occurrence was already modified or paid and was kept.",
                "nextTaskId"));
            return null;
        }

        if (next.ExpectedMovementId.HasValue)
        {
            await accountsGateway.DeleteExpectedMovementAsync(task.AccountId, next.ExpectedMovementId.Value, ct);
        }

        repository.Remove(next);
        return next.Id;
    }

    /// <summary>A responsible person receives the reminders, whose text anyone can write: they must belong to the account.</summary>
    private async Task<bool> CanBeResponsibleAsync(Guid accountId, Guid? responsibleUserId, Guid actorUserId, CancellationToken ct)
        => responsibleUserId is not { } userId || userId == actorUserId || await accountsGateway.IsMemberAsync(accountId, userId, ct);

    private static TaskReminder? MapReminder(TaskReminderDto? reminder)
        => reminder is null ? null : new TaskReminder(reminder.DaysBefore, reminder.Time, reminder.TimeZone, reminder.Text);

    private static ApplicationResult<T> ResponsibleNotMember<T>() where T : class?
        => ApplicationResult<T>.Failure(
            [new ErrorModel((int)TaskErrorCode.ResponsibleNotMember, "The responsible person must be a member of the account.", "responsibleUserId")]);

    private DateOnly ResolveToday(DateOnly? clientToday)
        => PlanSummaryCalculator.ResolveClientToday(clientToday, DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime));

    private static TaskRepeat ParseRepeat(int value)
        => Enum.IsDefined(typeof(TaskRepeat), value) ? (TaskRepeat)value : TaskRepeat.None;

    private static (PlanSubjectType Type, Guid Id)? ResolveSubject(PlanningTask task)
    {
        // Rule 3.1: if a legacy row has both GoalId and AssetId, Goal counts its cost.
        if (task.GoalId.HasValue)
        {
            return (PlanSubjectType.Project, task.GoalId.Value);
        }

        if (task.AssetId.HasValue)
        {
            return (PlanSubjectType.Asset, task.AssetId.Value);
        }

        return null;
    }

    private static bool BelongsToSubject(PlanningTask task, PlanSubjectType type, Guid subjectId)
        => ResolveSubject(task) is { } s && s.Type == type && s.Id == subjectId;

    private bool TryApplyRowVersion(PlanningTask task, string? rowVersionBase64)
    {
        if (string.IsNullOrWhiteSpace(rowVersionBase64))
        {
            return true;
        }

        try
        {
            var bytes = Convert.FromBase64String(rowVersionBase64);
            if (task.RowVersion.Length > 0 && !task.RowVersion.SequenceEqual(bytes))
            {
                return false;
            }

            repository.SetOriginalRowVersion(task, bytes);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static PlanningTaskOutput MapOutput(PlanningTask task, DateOnly today)
        => new(
            task.Id,
            task.AccountId,
            task.Title,
            task.Note,
            task.DueDate,
            task.DoneAt,
            (int)task.ComputeBucket(today),
            task.AssetId,
            task.GoalId,
            task.ExpectedAmount,
            task.ExpectedSubCategoryId,
            task.ExpectedPaymentMethodId,
            task.ExpectedMovementId,
            task.CreatedAt,
            task.UpdatedAt,
            task.UnitAmount,
            task.Quantity,
            (int)task.Repeat,
            task.RepeatUntil,
            task.AnchorDay,
            task.PreviousTaskId,
            task.ResponsibleUserId,
            task.PaidAmount,
            task.PaidOn,
            task.PaidByUserId,
            task.PaidFromReserve,
            task.LinkedExistingMovement,
            task.MovementState,
            task.RowVersion.Length > 0 ? Convert.ToBase64String(task.RowVersion) : null,
            task.Reminder is { } reminder ? new TaskReminderDto(reminder.DaysBefore, reminder.Time, reminder.TimeZone, reminder.Text) : null,
            task.ReminderUserId,
            task.RemindAtUtc is { } remindAt ? DateTime.SpecifyKind(remindAt, DateTimeKind.Utc) : null);

    /// <summary>
    /// What was paid for a project with movements linked straight to it. The movement of a task is left out: its task already
    /// counts it. Null when Accounts does not answer.
    /// </summary>
    private async Task<decimal?> GetPaidOutsideTasksAsync(
        Guid accountId, Guid goalId, IReadOnlyCollection<PlanningTask> accountTasks, CancellationToken ct)
    {
        var movements = await accountsGateway.GetProjectMovementsAsync(accountId, goalId, ct);
        var taskMovementIds = accountTasks.Where(t => t.ExpectedMovementId.HasValue).Select(t => t.ExpectedMovementId!.Value).ToHashSet();
        return movements?.Where(m => !taskMovementIds.Contains(m.Id)).Sum(m => m.Cost);
    }

    private static PlanSummaryOutput MapPlanSummary(PlanSummaryCalculation calc, bool movementsUnavailable)
        => new(
            (int)calc.SubjectType,
            calc.SubjectId,
            calc.PeriodEnd,
            calc.ToPay,
            calc.Paid,
            calc.Total,
            new PlanSavedBreakdownOutput(calc.SavedOnAccount, calc.SavedLinkedParts),
            calc.Missing,
            new PlanMonthlySavingOutput(calc.Monthly.Amount, calc.Monthly.Deposits, calc.Monthly.DueDate, calc.Monthly.TaskId, calc.Monthly.Needed),
            calc.TasksDone,
            calc.TasksTotal,
            calc.NextTaskId,
            calc.NextBillId,
            calc.Status,
            movementsUnavailable ? ["movements-unavailable"] : []);

    private static PlanTemplateOutput MapTemplate(PlanTemplate template)
    {
        var tasks = JsonSerializer.Deserialize<List<PlanTemplateTaskDto>>(template.TasksJson) ?? [];
        return new PlanTemplateOutput(
            template.Id,
            template.AccountId,
            template.Name,
            (int)template.Kind,
            template.TemplateKey,
            template.Color,
            tasks,
            template.CreatedAt);
    }

    private static ApplicationResult<T> Forbidden<T>() where T : class?
        => ApplicationResult<T>.Failure(
            [new ErrorModel((int)TaskErrorCode.Forbidden, "You do not have permission to access this budget.", "accountId")]);

    private static ApplicationResult<T> NotFound<T>() where T : class?
        => ApplicationResult<T>.Failure(
            [new ErrorModel((int)TaskErrorCode.NotFound, "Task not found.", "taskId")]);

    private static ApplicationResult<T> ConcurrencyConflict<T>() where T : class?
        => ApplicationResult<T>.Failure(
            [new ErrorModel((int)TaskErrorCode.ConcurrencyConflict, "This task was changed by someone else. Please reload.", "rowVersion")]);

    private static ApplicationResult<T> MapValidationFailure<T>(DomainResult validation) where T : class?
        => ApplicationResult<T>.Failure(
            validation.Errors.Select(e => new ErrorModel((int)e.Error, e.Message, e.FieldName)).ToList());
}
