using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Tasks.Contracts;
using Andor.Tasks.Domain;

namespace Andor.Tasks.Application;

public sealed class TasksService(
    ITaskRepository repository,
    IAccountsGateway accountsGateway,
    TimeProvider timeProvider) : ITasksService
{
    public async Task<ApplicationResult<TasksSummaryOutput>> ListAsync(
        Guid accountId,
        string? status,
        Guid? assetId,
        Guid? goalId,
        CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<TasksSummaryOutput>();
        }

        var tasks = await repository.GetByAccountAsync(accountId, status, assetId, goalId, ct);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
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

    public async Task<ApplicationResult<PlanningTaskOutput>> GetByIdAsync(Guid accountId, Guid taskId, CancellationToken ct)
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

        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, today));
    }

    public async Task<ApplicationResult<PlanningTaskOutput>> CreateAsync(CreateTaskRequest request, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(request.AccountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<PlanningTaskOutput>();
        }

        var openCount = await repository.CountOpenAsync(request.AccountId, ct);
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var details = new PlanningTaskDetails(
            request.Title,
            request.Note,
            request.DueDate,
            request.AssetId,
            request.GoalId,
            request.ExpectedAmount,
            request.ExpectedSubCategoryId,
            request.ExpectedPaymentMethodId);

        var (validation, task) = PlanningTask.Create(request.AccountId, details, utcNow, access.TasksMax, openCount);
        if (validation.IsFailure || task is null)
        {
            return MapValidationFailure<PlanningTaskOutput>(validation);
        }

        if (task.ExpectedAmount.HasValue && task.ExpectedSubCategoryId.HasValue)
        {
            var movementDate = task.DueDate ?? DateOnly.FromDateTime(utcNow);
            var movementId = await accountsGateway.CreateExpectedMovementAsync(
                request.AccountId,
                new CreateExpectedMovementCommand(
                    task.ExpectedSubCategoryId.Value,
                    task.ExpectedAmount.Value,
                    movementDate,
                    task.Title,
                    task.ExpectedPaymentMethodId,
                    task.AssetId,
                    task.GoalId),
                ct);

            if (movementId.HasValue)
            {
                task.AttachExpectedMovement(movementId.Value, utcNow);
            }
        }

        await repository.AddAsync(task, ct);
        await repository.SaveChangesAsync(ct);

        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, today));
    }

    public async Task<ApplicationResult<PlanningTaskOutput>> UpdateAsync(Guid taskId, UpdateTaskRequest request, CancellationToken ct)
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

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var details = new PlanningTaskDetails(
            request.Title,
            request.Note,
            request.DueDate,
            request.AssetId,
            request.GoalId,
            request.ExpectedAmount,
            request.ExpectedSubCategoryId,
            request.ExpectedPaymentMethodId);

        var validation = task.Update(details, utcNow);
        if (validation.IsFailure)
        {
            return MapValidationFailure<PlanningTaskOutput>(validation);
        }

        if (task.ExpectedMovementId is null && task.ExpectedAmount.HasValue && task.ExpectedSubCategoryId.HasValue)
        {
            var movementDate = task.DueDate ?? DateOnly.FromDateTime(utcNow);
            var movementId = await accountsGateway.CreateExpectedMovementAsync(
                request.AccountId,
                new CreateExpectedMovementCommand(
                    task.ExpectedSubCategoryId.Value,
                    task.ExpectedAmount.Value,
                    movementDate,
                    task.Title,
                    task.ExpectedPaymentMethodId,
                    task.AssetId,
                    task.GoalId),
                ct);

            if (movementId.HasValue)
            {
                task.AttachExpectedMovement(movementId.Value, utcNow);
            }
        }

        await repository.SaveChangesAsync(ct);
        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, today));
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

    public async Task<ApplicationResult<PlanningTaskOutput>> CompleteAsync(Guid accountId, Guid taskId, CancellationToken ct)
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
        task.Complete(utcNow);
        await repository.SaveChangesAsync(ct);

        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, today));
    }

    public async Task<ApplicationResult<PlanningTaskOutput>> ReopenAsync(Guid accountId, Guid taskId, CancellationToken ct)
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
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var validation = task.Reopen(utcNow, access.TasksMax, openCount);
        if (validation.IsFailure)
        {
            return MapValidationFailure<PlanningTaskOutput>(validation);
        }

        await repository.SaveChangesAsync(ct);
        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<PlanningTaskOutput>.Success(Data: MapOutput(task, today));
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
            task.UpdatedAt);

    private static ApplicationResult<T> Forbidden<T>() where T : class?
        => ApplicationResult<T>.Failure(
            [new ErrorModel((int)TaskErrorCode.Forbidden, "You do not have permission to access this budget.", "accountId")]);

    private static ApplicationResult<T> NotFound<T>() where T : class?
        => ApplicationResult<T>.Failure(
            [new ErrorModel((int)TaskErrorCode.NotFound, "Task not found.", "taskId")]);

    private static ApplicationResult<T> MapValidationFailure<T>(DomainResult validation) where T : class?
        => ApplicationResult<T>.Failure(
            validation.Errors.Select(e => new ErrorModel((int)e.Error, e.Message, e.FieldName)).ToList());
}
