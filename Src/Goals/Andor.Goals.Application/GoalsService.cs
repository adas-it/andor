using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;

namespace Andor.Goals.Application;

public sealed partial class GoalsService(
    IGoalRepository repository,
    IAccountsGateway accountsGateway,
    IAssetsGateway assetsGateway,
    TimeProvider timeProvider,
    IGoalCoverStorage? coverStorage = null) : IGoalsService
{
    private const long MaxCoverBytes = 2 * 1024 * 1024;
    private static readonly HashSet<string> AllowedCoverContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp"
    };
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

        var assetsMapResult = assetIds.Length > 0
            ? await assetsGateway.GetAssetsBatchAsync(accountId, assetIds, ct)
            : new Dictionary<Guid, AssetSnapshotDto>();
        var linksResult = await accountsGateway.GetCategoryLinksAsync(accountId, ct);

        var assetsUnavailable = assetIds.Length > 0 && assetsMapResult is null;
        var linksUnavailable = linksResult is null;
        var assetsMap = assetsMapResult ?? new Dictionary<Guid, AssetSnapshotDto>();
        var links = linksResult ?? [];
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        var warnings = new List<ErrorModel>();
        var anyProgressUnavailable = assetsUnavailable || linksUnavailable;

        var items = new List<GoalOutput>(goals.Count);
        foreach (var goal in goals)
        {
            var (currentAmount, movementsUnavailable) = await ComputeCurrentAmountAsync(goal, assetsMap, ct);
            var goalProgressAvailable = !assetsUnavailable && !linksUnavailable && !movementsUnavailable;
            if (movementsUnavailable)
            {
                anyProgressUnavailable = true;
            }

            var plannedMonthly = ComputePlannedMonthly(goal, assetsMap, links);
            items.Add(MapOutput(goal, currentAmount, plannedMonthly, today, assetsMap, goalProgressAvailable));
        }

        if (anyProgressUnavailable)
        {
            warnings.Add(new ErrorModel((int)GoalErrorCode.ProgressUnavailable, "Progress is not available right now.", "progress"));
        }

        CollectSharedFundingWarnings(goals, assetsMap, warnings);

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

        return ApplicationResult<GoalsSummaryOutput>.Success(Warnings: warnings, Data: summary);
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

        var assetsMapResult = assetIds.Length > 0
            ? await assetsGateway.GetAssetsBatchAsync(accountId, assetIds, ct)
            : new Dictionary<Guid, AssetSnapshotDto>();
        var linksResult = await accountsGateway.GetCategoryLinksAsync(accountId, ct);
        var movementsResult = await accountsGateway.GetGoalMovementsAsync(accountId, goalId, ct);

        var progressAvailable = (assetIds.Length == 0 || assetsMapResult is not null)
            && linksResult is not null
            && movementsResult is not null;

        var assetsMap = assetsMapResult ?? new Dictionary<Guid, AssetSnapshotDto>();
        var links = linksResult ?? [];
        var movements = movementsResult ?? [];
        var today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        var currentAmount = ComputeCurrentAmount(goal, assetsMap, movements);
        var plannedMonthly = ComputePlannedMonthly(goal, assetsMap, links);

        var warnings = new List<ErrorModel>();
        if (!progressAvailable)
        {
            warnings.Add(new ErrorModel((int)GoalErrorCode.ProgressUnavailable, "Progress is not available right now.", "progress"));
        }

        if (goal.CompletedAt is null && FundingAssetIds(goal, assetsMap).Length > 0)
        {
            var activeGoals = await repository.GetByAccountAsync(accountId, includeCompleted: false, ct);
            CollectSharedFundingWarningsForGoal(goal, activeGoals, assetsMap, warnings);
        }

        return ApplicationResult<GoalDetailOutput>.Success(
            Warnings: warnings,
            Data: new GoalDetailOutput(
                MapOutput(goal, currentAmount, plannedMonthly, today, assetsMap, progressAvailable),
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
            request.Notes,
            request.StartDate,
            request.People,
            request.TemplateKey,
            request.Color,
            request.CoverScene,
            request.Priority,
            request.IsFavorite,
            request.ResponsibleUserId,
            request.Details?.Select(d => new GoalDetailField(d.Label, d.Value)).ToList());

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

        if (!string.IsNullOrWhiteSpace(request.RowVersion) && goal.RowVersion.Length > 0)
        {
            var currentVersion = Convert.ToBase64String(goal.RowVersion);
            if (!string.Equals(currentVersion, request.RowVersion, StringComparison.Ordinal))
            {
                return ApplicationResult<GoalOutput>.Failure(
                    [new ErrorModel((int)GoalErrorCode.ConcurrencyConflict, "Goal was modified by another user.", "rowVersion")]);
            }
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var details = new GoalDetails(
            request.Name,
            (GoalKind)request.Kind,
            request.TargetAmount,
            request.Deadline,
            request.AboutAssetId,
            request.FundingAssetIds,
            request.Notes,
            request.StartDate,
            request.People,
            request.TemplateKey,
            request.Color,
            request.CoverScene,
            request.Priority,
            request.IsFavorite,
            request.ResponsibleUserId,
            request.Details?.Select(d => new GoalDetailField(d.Label, d.Value)).ToList());

        var validation = goal.Update(details, utcNow);
        if (validation.IsFailure)
        {
            return MapValidationFailure<GoalOutput>(validation);
        }

        await repository.SaveChangesAsync(ct);
        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<GoalOutput>.Success(Data: MapOutput(goal, 0m, 0m, today));
    }

    public async Task<ApplicationResult<GoalOutput>> UpdateAppearanceAsync(
        Guid accountId,
        Guid goalId,
        UpdateGoalAppearanceRequest request,
        CancellationToken ct)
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
        var appearance = new GoalAppearance(
            request.Color,
            request.CoverScene,
            request.Priority,
            request.IsFavorite,
            request.ResponsibleUserId,
            request.ResponsibleUserIdSpecified);

        var validation = goal.UpdateAppearance(appearance, utcNow);
        if (validation.IsFailure)
        {
            return MapValidationFailure<GoalOutput>(validation);
        }

        await repository.SaveChangesAsync(ct);
        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<GoalOutput>.Success(Data: MapOutput(goal, 0m, 0m, today));
    }

    public async Task<ApplicationResult<GoalOutput>> UploadCoverAsync(
        Guid accountId,
        Guid goalId,
        Stream content,
        string contentType,
        long length,
        CancellationToken ct)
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

        if (length <= 0 || length > MaxCoverBytes || !AllowedCoverContentTypes.Contains(contentType))
        {
            return ApplicationResult<GoalOutput>.Failure(
                [new ErrorModel((int)GoalErrorCode.InvalidCover, "Cover must be JPEG, PNG, or WebP and at most 2 MB.", "file")]);
        }

        if (coverStorage is null)
        {
            return ApplicationResult<GoalOutput>.Failure(
                [new ErrorModel((int)GoalErrorCode.InvalidCover, "Cover storage is not configured.", "file")]);
        }

        var ext = contentType.ToLowerInvariant() switch
        {
            "image/png" => "png",
            "image/webp" => "webp",
            _ => "jpg"
        };

        var oldBlob = goal.CoverBlobName;
        var newBlob = $"{accountId}/{goalId}/cover-{Guid.NewGuid():N}.{ext}";
        await coverStorage.UploadAsync(newBlob, content, contentType, ct);

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        goal.SetCover(newBlob, utcNow);
        await repository.SaveChangesAsync(ct);

        if (!string.IsNullOrWhiteSpace(oldBlob))
        {
            await coverStorage.DeleteAsync(oldBlob, ct);
        }

        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<GoalOutput>.Success(Data: MapOutput(goal, 0m, 0m, today));
    }

    public async Task<ApplicationResult<GoalCoverDownloadOutput>> GetCoverAsync(Guid accountId, Guid goalId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanView)
        {
            return Forbidden<GoalCoverDownloadOutput>();
        }

        var goal = await repository.GetByIdAsync(accountId, goalId, ct);
        if (goal is null)
        {
            return NotFound<GoalCoverDownloadOutput>();
        }

        if (string.IsNullOrWhiteSpace(goal.CoverBlobName) || coverStorage is null)
        {
            return ApplicationResult<GoalCoverDownloadOutput>.Failure(
                [new ErrorModel((int)GoalErrorCode.CoverNotFound, "Cover not found.", "cover")]);
        }

        var stream = await coverStorage.OpenReadAsync(goal.CoverBlobName, ct);
        if (stream is null)
        {
            return ApplicationResult<GoalCoverDownloadOutput>.Failure(
                [new ErrorModel((int)GoalErrorCode.CoverNotFound, "Cover not found.", "cover")]);
        }

        var contentType = goal.CoverBlobName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            ? "image/png"
            : goal.CoverBlobName.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
                ? "image/webp"
                : "image/jpeg";

        return ApplicationResult<GoalCoverDownloadOutput>.Success(
            Data: new GoalCoverDownloadOutput(stream, contentType, Path.GetFileName(goal.CoverBlobName)));
    }

    public async Task<ApplicationResult<GoalOutput>> DeleteCoverAsync(Guid accountId, Guid goalId, CancellationToken ct)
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

        var oldBlob = goal.CoverBlobName;
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        goal.ClearCover(utcNow);
        await repository.SaveChangesAsync(ct);

        if (!string.IsNullOrWhiteSpace(oldBlob) && coverStorage is not null)
        {
            await coverStorage.DeleteAsync(oldBlob, ct);
        }

        var today = DateOnly.FromDateTime(utcNow);
        return ApplicationResult<GoalOutput>.Success(Data: MapOutput(goal, 0m, 0m, today));
    }

    public async Task<ApplicationResult<GoalNoteOutput>> AddNoteAsync(
        Guid accountId,
        Guid goalId,
        Guid userId,
        CreateGoalNoteRequest request,
        CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<GoalNoteOutput>();
        }

        var goal = await repository.GetByIdAsync(accountId, goalId, ct);
        if (goal is null)
        {
            return NotFound<GoalNoteOutput>();
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var date = request.Date ?? DateOnly.FromDateTime(utcNow);
        var (validation, note) = goal.CreateNote(userId, date, request.Text, utcNow);
        if (validation.IsFailure || note is null)
        {
            return MapValidationFailure<GoalNoteOutput>(validation);
        }

        await repository.AddNoteAsync(note, ct);
        await repository.SaveChangesAsync(ct);

        return ApplicationResult<GoalNoteOutput>.Success(
            Data: new GoalNoteOutput(note.Id, note.UserId, note.Date, note.Text, note.CreatedAt));
    }

    public async Task<ApplicationResult<object?>> DeleteNoteAsync(Guid accountId, Guid goalId, Guid noteId, CancellationToken ct)
    {
        var access = await accountsGateway.GetPlanningAccessAsync(accountId, ct);
        if (access is null || !access.CanEdit)
        {
            return Forbidden<object?>();
        }

        var note = await repository.GetNoteAsync(accountId, goalId, noteId, ct);
        if (note is null)
        {
            return ApplicationResult<object?>.Failure(
                [new ErrorModel((int)GoalErrorCode.NoteNotFound, "Note not found.", "noteId")]);
        }

        await repository.DeleteNoteAsync(note, ct);
        await repository.SaveChangesAsync(ct);
        return ApplicationResult<object?>.Success(Data: new { deleted = true });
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

    public async Task<ApplicationResult<object?>> DeleteAsync(Guid accountId, Guid goalId, CancellationToken ct, Guid? userId = null)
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

        if (!string.IsNullOrWhiteSpace(goal.CoverBlobName) && coverStorage is not null)
        {
            await coverStorage.DeleteAsync(goal.CoverBlobName, ct);
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        repository.Remove(goal);
        await repository.EnqueueGoalDeletedEventAsync(accountId, goalId, userId ?? Guid.Empty, utcNow, ct);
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
            .Select(g => new GoalBatchItemOutput(
                g.Id,
                g.Name,
                (int)g.Kind,
                g.TargetAmount,
                g.CompletedAt,
                g.StartDate,
                g.Deadline,
                g.Color,
                g.CoverScene,
                g.TemplateKey))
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

    private async Task<(decimal Amount, bool Unavailable)> ComputeCurrentAmountAsync(
        Goal goal,
        IReadOnlyDictionary<Guid, AssetSnapshotDto> assetsMap,
        CancellationToken ct)
    {
        if (goal.Kind == GoalKind.PayOffDebt || FundingAssetIds(goal, assetsMap).Length > 0)
        {
            return (ComputeCurrentAmount(goal, assetsMap, []), false);
        }

        var movements = await accountsGateway.GetGoalMovementsAsync(goal.AccountId, goal.Id, ct);
        return movements is null
            ? (0m, true)
            : (ComputeCurrentAmount(goal, assetsMap, movements), false);
    }

    private static void CollectSharedFundingWarnings(
        IReadOnlyCollection<Goal> goals,
        IReadOnlyDictionary<Guid, AssetSnapshotDto> assetsMap,
        List<ErrorModel> warnings)
    {
        var activeGoals = goals.Where(g => g.CompletedAt is null).ToList();
        var byAsset = new Dictionary<Guid, List<Goal>>();
        foreach (var goal in activeGoals)
        {
            foreach (var assetId in FundingAssetIds(goal, assetsMap))
            {
                if (!byAsset.TryGetValue(assetId, out var list))
                {
                    list = [];
                    byAsset[assetId] = list;
                }

                list.Add(goal);
            }
        }

        foreach (var (_, sharedGoals) in byAsset)
        {
            if (sharedGoals.Count < 2)
            {
                continue;
            }

            var names = string.Join(", ", sharedGoals.Select(g => g.Name));
            warnings.Add(new ErrorModel(
                (int)GoalErrorCode.SharedFundingAsset,
                $"The same money counts for multiple goals: {names}.",
                "fundingAssetIds"));
        }
    }

    private static void CollectSharedFundingWarningsForGoal(
        Goal target,
        IReadOnlyCollection<Goal> activeGoals,
        IReadOnlyDictionary<Guid, AssetSnapshotDto> assetsMap,
        List<ErrorModel> warnings)
    {
        var targetFunding = FundingAssetIds(target, assetsMap).ToHashSet();
        if (targetFunding.Count == 0)
        {
            return;
        }

        var otherNames = activeGoals
            .Where(g => g.Id != target.Id && g.CompletedAt is null && FundingAssetIds(g, assetsMap).Any(targetFunding.Contains))
            .Select(g => g.Name)
            .Distinct()
            .ToList();

        foreach (var other in otherNames)
        {
            warnings.Add(new ErrorModel(
                (int)GoalErrorCode.SharedFundingAsset,
                $"This money also counts for {other}.",
                "fundingAssetIds"));
        }
    }

    private static decimal ComputeCurrentAmount(
        Goal goal,
        IReadOnlyDictionary<Guid, AssetSnapshotDto> assetsMap,
        IReadOnlyCollection<GoalMovementOutput> movements)
    {
        if (goal.Kind == GoalKind.PayOffDebt)
        {
            return DebtAssetId(goal, assetsMap) is { } debtAssetId && assetsMap.GetValueOrDefault(debtAssetId)?.DebtBalance is { } remaining
                ? Math.Max(0m, goal.TargetAmount - remaining)
                : 0m;
        }

        var funding = FundingAssetIds(goal, assetsMap);
        return funding.Length > 0
            ? funding.Sum(id => Math.Max(0m, assetsMap.GetValueOrDefault(id)?.EstimatedValue ?? 0m))
            : movements.Sum(m => Math.Abs(m.Value));
    }

    /// <summary>
    /// The assets whose money is saved for the goal. A house, a vehicle or a business is what a goal is about: its value is not
    /// progress, even when it was picked as the funding.
    /// </summary>
    private static Guid[] FundingAssetIds(Goal goal, IReadOnlyDictionary<Guid, AssetSnapshotDto> assetsMap)
        => [.. goal.FundingAssets.Select(f => f.AssetId).Where(id => !assetsMap.TryGetValue(id, out var asset) || asset.HoldsMoney)];

    /// <summary>The asset the goal is about, also when it was picked as the funding.</summary>
    private static Guid? RelatedAssetId(Goal goal, IReadOnlyDictionary<Guid, AssetSnapshotDto> assetsMap)
        => goal.AboutAssetId ?? goal.FundingAssets
            .Select(f => (Guid?)f.AssetId)
            .FirstOrDefault(id => assetsMap.TryGetValue(id!.Value, out var asset) && !asset.HoldsMoney);

    private static Guid? DebtAssetId(Goal goal, IReadOnlyDictionary<Guid, AssetSnapshotDto> assetsMap)
        => goal.AboutAssetId ?? goal.FundingAssets
            .Select(f => (Guid?)f.AssetId)
            .FirstOrDefault(id => assetsMap.GetValueOrDefault(id!.Value)?.DebtBalance is not null);

    private static decimal ComputePlannedMonthly(Goal goal, IReadOnlyDictionary<Guid, AssetSnapshotDto> assetsMap,
        IReadOnlyCollection<CategoryLinkSummaryDto> links)
    {
        var assetIds = FundingAssetIds(goal, assetsMap).ToHashSet();
        if (goal.Kind == GoalKind.PayOffDebt && DebtAssetId(goal, assetsMap) is { } debtAssetId)
        {
            assetIds.Add(debtAssetId);
        }

        return links
            .Where(link => link.GoalId == goal.Id || (link.AssetId is { } assetId && assetIds.Contains(assetId)))
            .Sum(link => link.PlannedMonthlyAmount ?? link.SubCategoryPlannedMonthly);
    }

    private static GoalOutput MapOutput(Goal goal, decimal currentAmount, decimal plannedMonthly, DateOnly today,
        IReadOnlyDictionary<Guid, AssetSnapshotDto>? assetsMap = null, bool progressAvailable = true)
    {
        assetsMap ??= new Dictionary<Guid, AssetSnapshotDto>();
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
            RelatedAssetId(goal, assetsMap),
            FundingAssetIds(goal, assetsMap),
            goal.Notes,
            goal.CompletedAt,
            goal.CreatedAt,
            goal.UpdatedAt,
            progressAvailable,
            goal.StartDate,
            goal.People,
            goal.TemplateKey,
            goal.Color,
            goal.CoverScene,
            !string.IsNullOrWhiteSpace(goal.CoverBlobName),
            goal.Priority,
            goal.IsFavorite,
            goal.ResponsibleUserId,
            goal.GetDetails().Select(d => new GoalDetailFieldDto(d.Label, d.Value)).ToList(),
            goal.NotesList
                .OrderByDescending(n => n.Date)
                .ThenByDescending(n => n.CreatedAt)
                .Select(n => new GoalNoteOutput(n.Id, n.UserId, n.Date, n.Text, n.CreatedAt))
                .ToList(),
            goal.RowVersion.Length > 0 ? Convert.ToBase64String(goal.RowVersion) : null);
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
