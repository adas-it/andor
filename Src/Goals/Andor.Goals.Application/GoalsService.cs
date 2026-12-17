using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;

namespace Andor.Goals.Application;

public sealed class GoalsService(
    IGoalRepository repository,
    IAccountsGateway accountsGateway,
    IAssetsGateway assetsGateway,
    TimeProvider timeProvider) : IGoalsService
{
    public async Task<ApplicationResult<GoalsSummaryOutput>> ListAsync(Guid accountId, bool includeCompleted, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<GoalsSummaryOutput>();
        }

        var goals = await repository.GetByAccountAsync(accountId, includeCompleted, ct);
        var assetIds = goals
            .SelectMany(g => g.FundingAssets.Select(f => f.AssetId).Concat(g.AboutAssetId.HasValue ? [g.AboutAssetId.Value] : []))
            .Distinct()
            .ToArray();

        var assetsMap = assetIds.Length > 0
            ? await assetsGateway.GetAssetsBatchAsync(accountId, assetIds, ct)
            : new Dictionary<Guid, AssetSnapshotDto>();

        var links = await accountsGateway.GetCategoryLinksAsync(accountId, ct);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        var items = new List<GoalOutput>(goals.Count);
        foreach (var goal in goals)
        {
            var currentAmount = await ComputeCurrentAmountAsync(goal, assetsMap, ct);
            var plannedMonthly = ComputePlannedMonthly(goal, links);
            items.Add(MapOutput(goal, currentAmount, plannedMonthly, today));
        }

        var active = items.Where(x => x.CompletedAt is null).ToList();
        var summary = new GoalsSummaryOutput(
            ActiveCount: active.Count,
            CompletedCount: items.Count(x => x.CompletedAt is not null),
            OnTrackCount: active.Count(x => x.PaceStatus == (int)GoalPaceStatus.OnTrack),
            BehindCount: active.Count(x => x.PaceStatus == (int)GoalPaceStatus.Behind),
            TotalTarget: active.Sum(x => x.TargetAmount),
            TotalAccumulated: active.Sum(x => x.CurrentAmount),
            TotalPlannedMonthly: active.Sum(x => x.PlannedMonthly),
            PlanLimit: access.GoalsMax,
            Items: items);

        return ApplicationResult<GoalsSummaryOutput>.Success(Data: summary);
    }

    public async Task<ApplicationResult<GoalDetailOutput>> GetByIdAsync(Guid accountId, Guid goalId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<GoalDetailOutput>();
        }

        var goal = await repository.GetByIdAsync(accountId, goalId, ct);
        if (goal is null)
        {
            return NotFound<GoalDetailOutput>();
        }

        var assetIds = goal.FundingAssets.Select(f => f.AssetId)
            .Concat(goal.AboutAssetId.HasValue ? [goal.AboutAssetId.Value] : [])
            .Distinct()
            .ToArray();

        var assetsMap = assetIds.Length > 0
            ? await assetsGateway.GetAssetsBatchAsync(accountId, assetIds, ct)
            : new Dictionary<Guid, AssetSnapshotDto>();

        var links = await accountsGateway.GetCategoryLinksAsync(accountId, ct);
        var movements = await accountsGateway.GetGoalMovementsAsync(accountId, goalId, ct);
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        var currentAmount = ComputeCurrentAmountFromLoaded(goal, assetsMap, movements);
        var plannedMonthly = ComputePlannedMonthly(goal, links);

        return ApplicationResult<GoalDetailOutput>.Success(Data: new GoalDetailOutput(
            MapOutput(goal, currentAmount, plannedMonthly, today),
            movements));
    }

    public async Task<ApplicationResult<GoalOutput>> CreateAsync(CreateGoalRequest request, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(request.AccountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<GoalOutput>();
        }

        var activeCount = await repository.CountActiveAsync(request.AccountId, ct);
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;

        var details = new GoalDetails(
            request.Name,
            (GoalKind)request.Kind,
            request.TargetAmount,
            request.Deadline,
            request.AboutAssetId,
            request.FundingAssetIds,
            request.Notes);

        var (validation, goal) = Goal.Create(request.AccountId, details, utcNow, access.GoalsMax, activeCount);
        if (validation.IsFailure || goal is null)
        {
            return MapValidationFailure<GoalOutput>(validation);
        }

        await repository.AddAsync(goal, ct);
        await repository.SaveChangesAsync(ct);

        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<GoalOutput>.Success(Data: MapOutput(goal, 0m, 0m, today));
    }

    public async Task<ApplicationResult<GoalOutput>> UpdateAsync(Guid goalId, UpdateGoalRequest request, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(request.AccountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<GoalOutput>();
        }

        var goal = await repository.GetByIdAsync(request.AccountId, goalId, ct);
        if (goal is null)
        {
            return NotFound<GoalOutput>();
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var details = new GoalDetails(
            request.Name,
            (GoalKind)request.Kind,
            request.TargetAmount,
            request.Deadline,
            request.AboutAssetId,
            request.FundingAssetIds,
            request.Notes);

        var validation = goal.Update(details, utcNow);
        if (validation.IsFailure)
        {
            return MapValidationFailure<GoalOutput>(validation);
        }

        await repository.SaveChangesAsync(ct);
        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<GoalOutput>.Success(Data: MapOutput(goal, 0m, 0m, today));
    }

    public async Task<ApplicationResult<GoalOutput>> CompleteAsync(Guid accountId, Guid goalId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<GoalOutput>();
        }

        var goal = await repository.GetByIdAsync(accountId, goalId, ct);
        if (goal is null)
        {
            return NotFound<GoalOutput>();
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        goal.Complete(utcNow);
        await repository.SaveChangesAsync(ct);

        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<GoalOutput>.Success(Data: MapOutput(goal, goal.TargetAmount, 0m, today));
    }

    public async Task<ApplicationResult<GoalOutput>> ReopenAsync(Guid accountId, Guid goalId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<GoalOutput>();
        }

        var goal = await repository.GetByIdAsync(accountId, goalId, ct);
        if (goal is null)
        {
            return NotFound<GoalOutput>();
        }

        var activeCount = await repository.CountActiveAsync(accountId, ct);
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var validation = goal.Reopen(utcNow, access.GoalsMax, activeCount);
        if (validation.IsFailure)
        {
            return MapValidationFailure<GoalOutput>(validation);
        }

        await repository.SaveChangesAsync(ct);
        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<GoalOutput>.Success(Data: MapOutput(goal, 0m, 0m, today));
    }

    public async Task<ApplicationResult<object?>> DeleteAsync(Guid accountId, Guid goalId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<object?>();
        }

        var goal = await repository.GetByIdAsync(accountId, goalId, ct);
        if (goal is null)
        {
            return NotFound<object?>();
        }

        repository.Remove(goal);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<object?>.Success(Data: null);
    }

    public async Task<ApplicationResult<IReadOnlyCollection<GoalBatchItemOutput>>> BatchLookupAsync(GoalBatchLookupRequest request, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(request.AccountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<IReadOnlyCollection<GoalBatchItemOutput>>();
        }

        var goals = await repository.GetByIdsAsync(request.AccountId, request.Ids, ct);
        var result = goals
            .Select(g => new GoalBatchItemOutput(g.Id, g.Name, (int)g.Kind, g.TargetAmount, g.CompletedAt))
            .ToList();

        return ApplicationResult<IReadOnlyCollection<GoalBatchItemOutput>>.Success(Data: result);
    }

    public async Task<ApplicationResult<GoalsUsageOutput>> GetUsageAsync(Guid accountId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<GoalsUsageOutput>();
        }

        var activeCount = await repository.CountActiveAsync(accountId, ct);
        return ApplicationResult<GoalsUsageOutput>.Success(Data: new GoalsUsageOutput(accountId, activeCount, access.GoalsMax));
    }

    private async Task<decimal> ComputeCurrentAmountAsync(
        Goal goal,
        IReadOnlyDictionary<Guid, AssetSnapshotDto> assetsMap,
        CancellationToken ct)
    {
        if (goal.Kind == GoalKind.PayOffDebt)
        {
            var debtAssetId = goal.AboutAssetId ?? goal.FundingAssets.FirstOrDefault()?.AssetId;
            if (debtAssetId.HasValue && assetsMap.TryGetValue(debtAssetId.Value, out var debtAsset))
            {
                var remainingDebt = debtAsset.DebtBalance ?? Math.Abs(debtAsset.EstimatedValue);
                return Math.Max(0m, goal.TargetAmount - remainingDebt);
            }

            return 0m;
        }

        if (goal.FundingAssets.Count > 0)
        {
            return goal.FundingAssets
                .Select(f => assetsMap.TryGetValue(f.AssetId, out var a) ? Math.Max(0m, a.EstimatedValue) : 0m)
                .Sum();
        }

        var movements = await accountsGateway.GetGoalMovementsAsync(goal.AccountId, goal.Id, ct);
        return movements.Sum(m => Math.Abs(m.Value));
    }

    private static decimal ComputeCurrentAmountFromLoaded(
        Goal goal,
        IReadOnlyDictionary<Guid, AssetSnapshotDto> assetsMap,
        IReadOnlyCollection<GoalMovementOutput> movements)
    {
        if (goal.Kind == GoalKind.PayOffDebt)
        {
            var debtAssetId = goal.AboutAssetId ?? goal.FundingAssets.FirstOrDefault()?.AssetId;
            if (debtAssetId.HasValue && assetsMap.TryGetValue(debtAssetId.Value, out var debtAsset))
            {
                var remainingDebt = debtAsset.DebtBalance ?? Math.Abs(debtAsset.EstimatedValue);
                return Math.Max(0m, goal.TargetAmount - remainingDebt);
            }

            return 0m;
        }

        if (goal.FundingAssets.Count > 0)
        {
            return goal.FundingAssets
                .Select(f => assetsMap.TryGetValue(f.AssetId, out var a) ? Math.Max(0m, a.EstimatedValue) : 0m)
                .Sum();
        }

        return movements.Sum(m => Math.Abs(m.Value));
    }

    private static decimal ComputePlannedMonthly(Goal goal, IReadOnlyCollection<CategoryLinkSummaryDto> links)
    {
        var fundingIds = goal.FundingAssets.Select(f => f.AssetId).ToHashSet();
        var total = 0m;

        foreach (var link in links)
        {
            var matchesGoal = link.GoalId == goal.Id;
            var matchesAsset = link.AssetId.HasValue
                && (fundingIds.Contains(link.AssetId.Value) || (goal.Kind == GoalKind.PayOffDebt && goal.AboutAssetId == link.AssetId));

            if (matchesGoal || matchesAsset)
            {
                total += link.PlannedMonthlyAmount ?? link.SubCategoryPlannedMonthly;
            }
        }

        return total;
    }

    private static GoalOutput MapOutput(Goal goal, decimal currentAmount, decimal plannedMonthly, DateOnly today)
    {
        var (progress, monthlyNeeded, pace, projected) = goal.ComputeProgress(currentAmount, plannedMonthly, today);
        return new GoalOutput(
            goal.Id,
            goal.AccountId,
            goal.Name,
            (int)goal.Kind,
            goal.TargetAmount,
            currentAmount,
            progress,
            monthlyNeeded,
            plannedMonthly,
            (int)pace,
            goal.Deadline,
            projected,
            goal.AboutAssetId,
            goal.FundingAssets.Select(f => f.AssetId).ToArray(),
            goal.Notes,
            goal.CompletedAt,
            goal.CreatedAt,
            goal.UpdatedAt);
    }

    private static ApplicationResult<T> Forbidden<T>() where T : class?
        => ApplicationResult<T>.Failure(
            [new ErrorModel((int)GoalErrorCode.Forbidden, "You do not have permission to access this budget.", "accountId")]);

    private static ApplicationResult<T> NotFound<T>() where T : class?
        => ApplicationResult<T>.Failure(
            [new ErrorModel((int)GoalErrorCode.NotFound, "Goal not found.", "goalId")]);

    private static ApplicationResult<T> MapValidationFailure<T>(DomainResult validation) where T : class?
    {
        var errors = validation.Errors
            .Select(e => new ErrorModel((int)e.Error, e.Message, e.FieldName))
            .ToList();
        return ApplicationResult<T>.Failure(errors);
    }
}
