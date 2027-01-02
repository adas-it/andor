using Andor.Foundation.Contracts.Results;
using Andor.Goals.Contracts;
using Andor.Goals.Domain;

namespace Andor.Goals.Application;

public record PlanningAccessDto(
    Guid AccountId,
    bool IsMember,
    bool CanView,
    bool CanEdit,
    Guid BillingOwnerId,
    string Currency,
    int? AssetsMax,
    int? GoalsMax,
    int? TasksMax);

public record CategoryLinkSummaryDto(
    Guid SubCategoryId,
    Guid? AssetId,
    Guid? GoalId,
    decimal? PlannedMonthlyAmount,
    decimal SubCategoryPlannedMonthly);

public record AssetSnapshotDto(
    Guid Id,
    string Name,
    int Type,
    decimal CurrentValue,
    decimal EstimatedValue,
    decimal? DebtBalance,
    bool Archived)
{
    private const int RealEstate = 2;
    private const int Vehicle = 3;
    private const int Business = 4;

    /// <summary>Money that can pay for a goal, unlike a house, a vehicle or a business.</summary>
    public bool HoldsMoney => Type is not (RealEstate or Vehicle or Business);
}

public interface IGoalCoverStorage
{
    Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken ct);
    Task<Stream?> OpenReadAsync(string blobName, CancellationToken ct);
    Task DeleteAsync(string blobName, CancellationToken ct);
}

public interface IGoalRepository
{
    Task<IReadOnlyCollection<Goal>> GetByAccountAsync(Guid accountId, bool includeCompleted, CancellationToken ct);
    Task<Goal?> GetByIdAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<IReadOnlyCollection<Goal>> GetByIdsAsync(Guid accountId, IReadOnlyCollection<Guid> ids, CancellationToken ct);
    Task<int> CountActiveAsync(Guid accountId, CancellationToken ct);
    Task AddAsync(Goal goal, CancellationToken ct);
    Task AddNoteAsync(GoalNote note, CancellationToken ct);
    Task<GoalNote?> GetNoteAsync(Guid accountId, Guid goalId, Guid noteId, CancellationToken ct);
    Task DeleteNoteAsync(GoalNote note, CancellationToken ct);
    Task EnqueueGoalDeletedEventAsync(Guid accountId, Guid goalId, Guid userId, DateTime utcNow, CancellationToken ct);
    Task<IReadOnlyList<ProjectQuote>> GetQuotesAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ProjectQuote?> GetQuoteAsync(Guid accountId, Guid goalId, Guid quoteId, CancellationToken ct);
    Task AddQuoteAsync(ProjectQuote quote, CancellationToken ct);
    void RemoveQuote(ProjectQuote quote);
    Task<IReadOnlyList<TripItineraryItem>> GetItineraryAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<TripItineraryItem?> GetItineraryItemAsync(Guid accountId, Guid goalId, Guid itemId, CancellationToken ct);
    Task AddItineraryItemAsync(TripItineraryItem item, CancellationToken ct);
    void RemoveItineraryItem(TripItineraryItem item);
    Task<IReadOnlyList<ProjectChecklistItem>> GetChecklistAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ProjectChecklistItem?> GetChecklistItemAsync(Guid accountId, Guid goalId, Guid itemId, CancellationToken ct);
    Task AddChecklistItemAsync(ProjectChecklistItem item, CancellationToken ct);
    void RemoveChecklistItem(ProjectChecklistItem item);
    Task SaveChangesAsync(CancellationToken ct);
    void Remove(Goal goal);
}

public interface IAccountsGateway
{
    Task<PlanningAccessDto?> GetPlanningAccessAsync(Guid accountId, CancellationToken ct);
    Task<IReadOnlyCollection<CategoryLinkSummaryDto>?> GetCategoryLinksAsync(Guid accountId, CancellationToken ct);
    Task<IReadOnlyCollection<GoalMovementOutput>?> GetGoalMovementsAsync(Guid accountId, Guid goalId, CancellationToken ct);
}

public interface IAssetsGateway
{
    Task<IReadOnlyDictionary<Guid, AssetSnapshotDto>?> GetAssetsBatchAsync(Guid accountId, IReadOnlyCollection<Guid> assetIds, CancellationToken ct);
}

public interface IGoalsService
{
    Task<ApplicationResult<GoalsSummaryOutput>> ListAsync(Guid accountId, bool includeCompleted, CancellationToken ct);
    Task<ApplicationResult<GoalDetailOutput>> GetByIdAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ApplicationResult<GoalOutput>> CreateAsync(CreateGoalRequest request, CancellationToken ct);
    Task<ApplicationResult<GoalOutput>> UpdateAsync(Guid goalId, UpdateGoalRequest request, CancellationToken ct);
    Task<ApplicationResult<GoalOutput>> UpdateAppearanceAsync(Guid accountId, Guid goalId, UpdateGoalAppearanceRequest request, CancellationToken ct);
    Task<ApplicationResult<GoalOutput>> UploadCoverAsync(Guid accountId, Guid goalId, Stream content, string contentType, long length, CancellationToken ct);
    Task<ApplicationResult<GoalCoverDownloadOutput>> GetCoverAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ApplicationResult<GoalOutput>> DeleteCoverAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ApplicationResult<GoalNoteOutput>> AddNoteAsync(Guid accountId, Guid goalId, Guid userId, CreateGoalNoteRequest request, CancellationToken ct);
    Task<ApplicationResult<object?>> DeleteNoteAsync(Guid accountId, Guid goalId, Guid noteId, CancellationToken ct);
    Task<ApplicationResult<GoalOutput>> CompleteAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ApplicationResult<GoalOutput>> ReopenAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ApplicationResult<object?>> DeleteAsync(Guid accountId, Guid goalId, CancellationToken ct, Guid? userId = null);
    Task<ApplicationResult<IReadOnlyCollection<GoalBatchItemOutput>>> BatchLookupAsync(GoalBatchLookupRequest request, CancellationToken ct);
    Task<ApplicationResult<GoalsUsageOutput>> GetUsageAsync(Guid accountId, CancellationToken ct);
    Task<ApplicationResult<ProjectWorkspaceOutput>> GetWorkspaceAsync(Guid accountId, Guid goalId, CancellationToken ct);
    Task<ApplicationResult<ProjectQuoteOutput>> AddQuoteAsync(Guid accountId, Guid goalId, UpsertProjectQuoteRequest request, CancellationToken ct);
    Task<ApplicationResult<ProjectQuoteOutput>> UpdateQuoteAsync(Guid accountId, Guid goalId, Guid quoteId, UpsertProjectQuoteRequest request, CancellationToken ct);
    Task<ApplicationResult<ProjectQuoteOutput>> SelectQuoteAsync(Guid accountId, Guid goalId, Guid quoteId, SelectProjectQuoteRequest? request, CancellationToken ct);
    Task<ApplicationResult<object?>> DeleteQuoteAsync(Guid accountId, Guid goalId, Guid quoteId, CancellationToken ct);
    Task<ApplicationResult<TripItineraryItemOutput>> AddItineraryItemAsync(Guid accountId, Guid goalId, UpsertTripItineraryItemRequest request, CancellationToken ct);
    Task<ApplicationResult<TripItineraryItemOutput>> UpdateItineraryItemAsync(Guid accountId, Guid goalId, Guid itemId, UpsertTripItineraryItemRequest request, CancellationToken ct);
    Task<ApplicationResult<object?>> DeleteItineraryItemAsync(Guid accountId, Guid goalId, Guid itemId, CancellationToken ct);
    Task<ApplicationResult<ProjectChecklistItemOutput>> AddChecklistItemAsync(Guid accountId, Guid goalId, UpsertProjectChecklistItemRequest request, CancellationToken ct);
    Task<ApplicationResult<ProjectChecklistItemOutput>> UpdateChecklistItemAsync(Guid accountId, Guid goalId, Guid itemId, UpsertProjectChecklistItemRequest request, CancellationToken ct);
    Task<ApplicationResult<ProjectChecklistItemOutput>> ToggleChecklistItemAsync(Guid accountId, Guid goalId, Guid itemId, bool isDone, CancellationToken ct);
    Task<ApplicationResult<object?>> DeleteChecklistItemAsync(Guid accountId, Guid goalId, Guid itemId, CancellationToken ct);
}
