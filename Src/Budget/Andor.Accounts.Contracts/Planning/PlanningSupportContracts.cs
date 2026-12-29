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

/// <summary>Whether a user belongs to the account (a task can only be assigned to a member).</summary>
public sealed record PlanningMemberOutput(bool IsMember);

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
    int? AssetRole = null,
    Guid? PlanningTaskId = null,
    bool Paid = false,
    Guid? PaidByUserId = null);

public sealed record CreateExpectedMovementFromTaskOutput(Guid MovementId);

public sealed record UpdateExpectedMovementFromTaskInput(
    string Title,
    DateTime DueDate,
    decimal Amount,
    Guid SubCategoryId,
    Guid? PaymentMethodId = null,
    Guid? AssetId = null,
    int? AssetRole = null,
    Guid? GoalId = null);

public sealed record RealizeExpectedMovementInput(
    decimal Amount,
    DateTime Date,
    Guid? PaidByUserId = null,
    Guid? PlanningTaskId = null,
    Guid? AssetId = null,
    int? AssetRole = null,
    Guid? GoalId = null);

public sealed record RevertExpectedMovementInput(
    bool UnlinkOnly = false,
    decimal? ExpectedAmount = null,
    DateTime? ExpectedDate = null);

public sealed record MovementMatchOutput(
    Guid MovementId,
    string Name,
    decimal Amount,
    DateOnly Date,
    Guid? UserId);

public sealed record PlanningTransferInput(
    Guid BrokerId,
    string Direction,
    decimal Amount,
    DateTime Date,
    Guid? PaymentMethodId = null,
    string? Name = null,
    Guid? TransferId = null);

/// <summary>AI imports of the account's plan this month. <paramref name="Limit"/> null: no quota of imports.</summary>
public sealed record PlanningAiBalanceOutput(bool CanImport, int Used, long? Limit);

/// <summary>Tokens of one reading made by a planning service. <paramref name="Charged"/> false: it gave nothing usable.</summary>
public sealed record PlanningAiUsageInput(string Model, long InputTokens, long OutputTokens, bool Charged);

public sealed record PlanningTransferOutput(
    Guid MovementId,
    Guid PaymentMethodId);
