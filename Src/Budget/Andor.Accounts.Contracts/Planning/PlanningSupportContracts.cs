using Andor.Accounts.Contracts.FinancialMovements.Response;

namespace Andor.Accounts.Contracts.Planning;

/// <summary>Returned by Accounts to Assets, Goals, and Tasks when authorizing a caller for an account.</summary>
public sealed record PlanningAccessOutput(
    bool IsMember,
    bool CanView,
    bool CanEdit,
    Guid BillingOwnerId,
    string Currency,
    int? AssetsMax = null,
    int? GoalsMax = null,
    int? TasksMax = null);

public sealed record AssetMovementQueryItem(Guid AssetId, DateOnly ValueDate);

public sealed record AssetMovementsQueryInput(int Year, List<AssetMovementQueryItem> Assets);

public sealed record AssetMovementsSummaryOutput(
    Guid AssetId,
    decimal SumSinceValueDate,
    decimal YearTotal,
    int MovementCount,
    decimal DebtPaymentsSinceValueDate = 0m,
    decimal YearExpenses = 0m,
    decimal AcquisitionTotal = 0m,
    decimal LoanDisbursementTotal = 0m);

public sealed record AssetLinkedMovementsOutput(
    Guid AssetId,
    List<FinancialMovementOutput> Movements);

public sealed record LinkAssetMovementsInput(
    List<Guid> MovementIds,
    int Role);

public sealed record UnlinkAssetMovementsInput(
    List<Guid> MovementIds);

public sealed record AssetLinkBatchOutput(int UpdatedCount);

public sealed record GoalMovementsSummaryOutput(
    Guid GoalId,
    decimal TotalAmount,
    List<FinancialMovementOutput> Movements);

public sealed record CreateExpectedMovementFromTaskInput(
    string Title,
    DateTime DueDate,
    decimal Amount,
    Guid SubCategoryId,
    Guid? PaymentMethodId,
    Guid? AssetId,
    Guid? GoalId,
    int? AssetRole = null);

public sealed record CreateExpectedMovementFromTaskOutput(Guid MovementId);
