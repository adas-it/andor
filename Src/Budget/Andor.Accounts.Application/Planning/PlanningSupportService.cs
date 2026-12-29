using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Planning;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CategoryLinks.Repositories;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Planning;

public interface IPlanningSupportService
{
    Task<ApplicationResult<List<AssetMovementsSummaryOutput>?>> GetAssetMovementSummariesAsync(
        AccountId accountId, AssetMovementsQueryInput input, CancellationToken cancellationToken);

    Task<ApplicationResult<AssetLinkedMovementsOutput?>> GetAssetLinkedMovementsAsync(
        AccountId accountId, Guid assetId, CancellationToken cancellationToken);

    Task<ApplicationResult<AssetLinkBatchOutput?>> LinkMovementsToAssetAsync(
        AccountId accountId, Guid assetId, LinkAssetMovementsInput input, CancellationToken cancellationToken);

    Task<ApplicationResult<AssetLinkBatchOutput?>> UnlinkMovementsFromAssetAsync(
        AccountId accountId, Guid assetId, UnlinkAssetMovementsInput input, CancellationToken cancellationToken);

    Task<ApplicationResult<List<Andor.Accounts.Contracts.FinancialMovements.Response.FinancialMovementOutput>?>> SearchMovementsForPlanningAsync(
        AccountId accountId, string? query, int? year, int? month, bool unlinkedOnly, CancellationToken cancellationToken);

    Task<ApplicationResult<GoalMovementsSummaryOutput?>> GetGoalMovementsSummaryAsync(
        AccountId accountId, Guid goalId, CancellationToken cancellationToken);

    Task<ApplicationResult<CreateExpectedMovementFromTaskOutput?>> CreateExpectedMovementFromTaskAsync(
        AccountId accountId, CreateExpectedMovementFromTaskInput input, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<object?>> UpdateExpectedMovementFromTaskAsync(
        AccountId accountId, Guid movementId, UpdateExpectedMovementFromTaskInput input, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<object?>> RealizeExpectedMovementAsync(
        AccountId accountId, Guid movementId, RealizeExpectedMovementInput input, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<object?>> RevertExpectedMovementAsync(
        AccountId accountId, Guid movementId, RevertExpectedMovementInput input, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<object?>> DeleteExpectedMovementAsync(
        AccountId accountId, Guid movementId, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<MovementMatchOutput?>> FindMatchingMovementAsync(
        AccountId accountId, decimal amount, DateOnly dueDate, Guid subCategoryId, CancellationToken cancellationToken);

    Task<ApplicationResult<PlanningTransferOutput?>> CreateInvestmentTransferAsync(
        AccountId accountId, PlanningTransferInput input, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<PlanningTransferOutput?>> UpdateInvestmentTransferAsync(
        AccountId accountId, Guid transferId, PlanningTransferInput input, ApplicationUser user, CancellationToken cancellationToken);

    Task<ApplicationResult<object?>> DeleteInvestmentTransferAsync(
        AccountId accountId, Guid transferId, ApplicationUser user, CancellationToken cancellationToken);

    Task ClearAssetLinksAsync(AccountId accountId, Guid assetId, CancellationToken cancellationToken);

    Task ClearGoalLinksAsync(AccountId accountId, Guid goalId, CancellationToken cancellationToken);
}

public sealed class PlanningSupportService(
    IPlanningQueriesRepository queries,
    ICategoryLinkRepository linksRepository,
    IAccountQueriesRepository accounts,
    IMovementOutputBuilder outputBuilder,
    IFinancialMovementCommandsService movementCommands) : IPlanningSupportService
{
    public async Task<ApplicationResult<List<AssetMovementsSummaryOutput>?>> GetAssetMovementSummariesAsync(
        AccountId accountId, AssetMovementsQueryInput input, CancellationToken cancellationToken)
    {
        var items = input.Assets ?? [];
        var summaries = await queries.GetAssetMovementSummariesAsync(accountId, input.Year, items, cancellationToken);
        return ApplicationResult<List<AssetMovementsSummaryOutput>?>.Success(Data: summaries);
    }

    public async Task<ApplicationResult<AssetLinkedMovementsOutput?>> GetAssetLinkedMovementsAsync(
        AccountId accountId, Guid assetId, CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<AssetLinkedMovementsOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var movements = await queries.GetAssetMovementsAsync(accountId, assetId, cancellationToken);
        var built = await outputBuilder.BuildAsync(account, movements, null, cancellationToken);
        return ApplicationResult<AssetLinkedMovementsOutput?>.Success(Data: new AssetLinkedMovementsOutput(assetId, built));
    }

    public async Task<ApplicationResult<AssetLinkBatchOutput?>> LinkMovementsToAssetAsync(
        AccountId accountId, Guid assetId, LinkAssetMovementsInput input, CancellationToken cancellationToken)
    {
        if (assetId == Guid.Empty)
        {
            return ApplicationResult<AssetLinkBatchOutput?>.Failure(
                [new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Invalid asset id.", "assetId")]);
        }

        if (!Enum.IsDefined(typeof(AssetMovementRole), input.Role))
        {
            return ApplicationResult<AssetLinkBatchOutput?>.Failure(
                [new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Invalid asset movement role.", "role")]);
        }

        var ids = (input.MovementIds ?? []).Where(id => id != Guid.Empty).Distinct().Take(200).ToList();
        var count = await queries.LinkMovementsToAssetAsync(accountId, assetId, ids, (AssetMovementRole)input.Role, cancellationToken);
        return ApplicationResult<AssetLinkBatchOutput?>.Success(Data: new AssetLinkBatchOutput(count));
    }

    public async Task<ApplicationResult<AssetLinkBatchOutput?>> UnlinkMovementsFromAssetAsync(
        AccountId accountId, Guid assetId, UnlinkAssetMovementsInput input, CancellationToken cancellationToken)
    {
        var ids = (input.MovementIds ?? []).Where(id => id != Guid.Empty).Distinct().Take(200).ToList();
        var count = await queries.UnlinkMovementsFromAssetAsync(accountId, assetId, ids, cancellationToken);
        return ApplicationResult<AssetLinkBatchOutput?>.Success(Data: new AssetLinkBatchOutput(count));
    }

    public async Task<ApplicationResult<List<Andor.Accounts.Contracts.FinancialMovements.Response.FinancialMovementOutput>?>> SearchMovementsForPlanningAsync(
        AccountId accountId, string? query, int? year, int? month, bool unlinkedOnly, CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<List<Andor.Accounts.Contracts.FinancialMovements.Response.FinancialMovementOutput>?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var movements = await queries.SearchMovementsForPlanningAsync(accountId, query, year, month, unlinkedOnly, cancellationToken);
        var built = await outputBuilder.BuildAsync(account, movements, null, cancellationToken);
        return ApplicationResult<List<Andor.Accounts.Contracts.FinancialMovements.Response.FinancialMovementOutput>?>.Success(Data: built);
    }

    public async Task<ApplicationResult<GoalMovementsSummaryOutput?>> GetGoalMovementsSummaryAsync(
        AccountId accountId, Guid goalId, CancellationToken cancellationToken)
    {
        var account = await accounts.GetPartialAsync(accountId, AccountParts.Classification, cancellationToken);
        if (account is null)
        {
            return ApplicationResult<GoalMovementsSummaryOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        var movements = await queries.GetGoalMovementsAsync(accountId, goalId, cancellationToken);
        var built = await outputBuilder.BuildAsync(account, movements, null, cancellationToken);
        var total = decimal.Round(movements.Where(m => m.Status == MovementStatus.Accomplished).Sum(m => m.Value), 2);
        return ApplicationResult<GoalMovementsSummaryOutput?>.Success(Data: new GoalMovementsSummaryOutput(goalId, total, built));
    }

    public async Task<ApplicationResult<CreateExpectedMovementFromTaskOutput?>> CreateExpectedMovementFromTaskAsync(
        AccountId accountId, CreateExpectedMovementFromTaskInput input, ApplicationUser user, CancellationToken cancellationToken)
    {
        var pmId = input.PaymentMethodId;
        if (pmId is null || pmId == Guid.Empty)
        {
            pmId = await queries.GetFirstActivePaymentMethodIdAsync(accountId, cancellationToken);
        }

        if (pmId is null || pmId == Guid.Empty)
        {
            return ApplicationResult<CreateExpectedMovementFromTaskOutput?>.Failure(
                [new ErrorModel((int)AccountErrorCode.NoActivePaymentMethod, "Account has no active payment method.", "paymentMethodId")]);
        }

        var resolvedRole = input.AssetId is null
            ? (AssetMovementRole?)null
            : input.AssetRole is { } r && Enum.IsDefined(typeof(AssetMovementRole), r)
                ? (AssetMovementRole)r
                : AssetMovementRole.Expense;

        var data = new MovementData(
            Date: input.DueDate,
            Name: input.Title,
            Description: null,
            Value: input.Amount,
            Status: input.Paid ? MovementStatus.Accomplished : MovementStatus.Expected,
            SubCategoryId: SubCategoryId.Load(input.SubCategoryId),
            Lines: null,
            PaymentMethodId: PaymentMethodId.Load(pmId.Value))
        {
            AssetId = input.AssetId,
            AssetRole = resolvedRole,
            GoalId = input.GoalId,
            PlanningTaskId = input.PlanningTaskId,
        };

        var cmd = new AddFinancialMovementCommand(accountId, data, user, cancellationToken)
        {
            FinancialMovementId = FinancialMovementId.New(),
            Origin = MovementOrigin.Manual,
            OriginDetail = "Task",
        };

        var result = await movementCommands.AddAsync(cmd);
        if (result.IsFailure || result.Data is null)
        {
            return ApplicationResult<CreateExpectedMovementFromTaskOutput?>.Failure([.. result.Errors]);
        }

        return ApplicationResult<CreateExpectedMovementFromTaskOutput?>.Success(
            Data: new CreateExpectedMovementFromTaskOutput(result.Data.Id));
    }

    public async Task<ApplicationResult<object?>> UpdateExpectedMovementFromTaskAsync(
        AccountId accountId, Guid movementId, UpdateExpectedMovementFromTaskInput input, ApplicationUser user, CancellationToken cancellationToken)
    {
        var movement = await queries.GetMovementForPlanningAsync(accountId, movementId, cancellationToken);
        if (movement is null || (movement.PlanningTaskId is null && movement.OriginDetail != "Task"))
        {
            return ApplicationResult<object?>.Failure([new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Task movement not found.", "movementId")]);
        }

        var pmId = input.PaymentMethodId is { } p && p != Guid.Empty ? PaymentMethodId.Load(p) : movement.PaymentMethodId;
        var resolvedRole = input.AssetId is null
            ? (AssetMovementRole?)null
            : input.AssetRole is { } r && Enum.IsDefined(typeof(AssetMovementRole), r)
                ? (AssetMovementRole)r
                : movement.AssetRole ?? AssetMovementRole.Expense;

        var data = new MovementData(
            Date: input.DueDate,
            Name: input.Title,
            Description: movement.Description,
            Value: input.Amount,
            Status: movement.Status,
            SubCategoryId: SubCategoryId.Load(input.SubCategoryId),
            Lines: null,
            PaymentMethodId: pmId)
        {
            AssetId = input.AssetId,
            AssetRole = resolvedRole,
            GoalId = input.GoalId,
            PlanningTaskId = movement.PlanningTaskId,
        };

        var cmd = new EditFinancialMovementCommand(accountId, FinancialMovementId.Load(movementId), data, user, cancellationToken)
        {
            OriginDetail = "Task",
        };

        var result = await movementCommands.EditAsync(cmd);
        return result.IsFailure
            ? ApplicationResult<object?>.Failure([.. result.Errors])
            : ApplicationResult<object?>.Success(Data: null);
    }

    public async Task<ApplicationResult<object?>> RealizeExpectedMovementAsync(
        AccountId accountId, Guid movementId, RealizeExpectedMovementInput input, ApplicationUser user, CancellationToken cancellationToken)
    {
        var movement = await queries.GetMovementForPlanningAsync(accountId, movementId, cancellationToken);
        if (movement is null)
        {
            return ApplicationResult<object?>.Failure([new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Movement not found.", "movementId")]);
        }

        // If linking an existing already-accomplished movement (not originally from a task)
        if (movement.Status == MovementStatus.Accomplished && movement.PlanningTaskId is null && input.PlanningTaskId.HasValue)
        {
            var existingRole = input.AssetId is null
                ? (AssetMovementRole?)null
                : input.AssetRole is { } er && Enum.IsDefined(typeof(AssetMovementRole), er)
                    ? (AssetMovementRole)er
                    : AssetMovementRole.Expense;

            var linkData = new MovementData(
                Date: movement.Date,
                Name: movement.Name,
                Description: movement.Description,
                Value: movement.Value,
                Status: MovementStatus.Accomplished,
                SubCategoryId: movement.SubCategoryId,
                Lines: null,
                PaymentMethodId: movement.PaymentMethodId)
            {
                AssetId = input.AssetId ?? movement.AssetId,
                AssetRole = existingRole ?? movement.AssetRole,
                GoalId = input.GoalId ?? movement.GoalId,
                PlanningTaskId = input.PlanningTaskId,
            };

            var linkCmd = new EditFinancialMovementCommand(accountId, FinancialMovementId.Load(movementId), linkData, user, cancellationToken)
            {
                OriginDetail = "Task",
            };
            var linkResult = await movementCommands.EditAsync(linkCmd);
            return linkResult.IsFailure
                ? ApplicationResult<object?>.Failure([.. linkResult.Errors])
                : ApplicationResult<object?>.Success(Data: null);
        }

        if (movement.PlanningTaskId is null && movement.OriginDetail != "Task")
        {
            return ApplicationResult<object?>.Failure([new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Movement is not linked to a task.", "movementId")]);
        }

        var role = (input.AssetId ?? movement.AssetId) is null
            ? (AssetMovementRole?)null
            : input.AssetRole is { } r && Enum.IsDefined(typeof(AssetMovementRole), r)
                ? (AssetMovementRole)r
                : movement.AssetRole ?? AssetMovementRole.Expense;

        var data = new MovementData(
            Date: input.Date,
            Name: movement.Name,
            Description: movement.Description,
            Value: input.Amount,
            Status: MovementStatus.Accomplished,
            SubCategoryId: movement.SubCategoryId,
            Lines: null,
            PaymentMethodId: movement.PaymentMethodId)
        {
            AssetId = input.AssetId ?? movement.AssetId,
            AssetRole = role,
            GoalId = input.GoalId ?? movement.GoalId,
            PlanningTaskId = input.PlanningTaskId ?? movement.PlanningTaskId,
        };

        var cmd = new EditFinancialMovementCommand(accountId, FinancialMovementId.Load(movementId), data, user, cancellationToken)
        {
            OriginDetail = "Task",
        };
        var result = await movementCommands.EditAsync(cmd);
        return result.IsFailure
            ? ApplicationResult<object?>.Failure([.. result.Errors])
            : ApplicationResult<object?>.Success(Data: null);
    }

    public async Task<ApplicationResult<object?>> RevertExpectedMovementAsync(
        AccountId accountId, Guid movementId, RevertExpectedMovementInput input, ApplicationUser user, CancellationToken cancellationToken)
    {
        var movement = await queries.GetMovementForPlanningAsync(accountId, movementId, cancellationToken);
        if (movement is null || (movement.PlanningTaskId is null && movement.OriginDetail != "Task"))
        {
            return ApplicationResult<object?>.Failure([new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Task movement not found.", "movementId")]);
        }

        if (input.UnlinkOnly)
        {
            await queries.UnlinkMovementFromTaskAsync(accountId, movementId, cancellationToken);
            return ApplicationResult<object?>.Success(Data: null);
        }

        var data = new MovementData(
            Date: input.ExpectedDate ?? movement.Date,
            Name: movement.Name,
            Description: movement.Description,
            Value: input.ExpectedAmount ?? movement.Value,
            Status: MovementStatus.Expected,
            SubCategoryId: movement.SubCategoryId,
            Lines: null,
            PaymentMethodId: movement.PaymentMethodId)
        {
            AssetId = movement.AssetId,
            AssetRole = movement.AssetRole,
            GoalId = movement.GoalId,
            PlanningTaskId = movement.PlanningTaskId,
        };

        var cmd = new EditFinancialMovementCommand(accountId, FinancialMovementId.Load(movementId), data, user, cancellationToken)
        {
            OriginDetail = "Task",
        };
        var result = await movementCommands.EditAsync(cmd);
        return result.IsFailure
            ? ApplicationResult<object?>.Failure([.. result.Errors])
            : ApplicationResult<object?>.Success(Data: null);
    }

    public async Task<ApplicationResult<object?>> DeleteExpectedMovementAsync(
        AccountId accountId, Guid movementId, ApplicationUser user, CancellationToken cancellationToken)
    {
        var movement = await queries.GetMovementForPlanningAsync(accountId, movementId, cancellationToken);
        if (movement is null || (movement.PlanningTaskId is null && movement.OriginDetail != "Task"))
        {
            return ApplicationResult<object?>.Failure([new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Task movement not found.", "movementId")]);
        }

        var cmd = new DeleteFinancialMovementCommand(accountId, FinancialMovementId.Load(movementId), user, cancellationToken);
        var result = await movementCommands.DeleteAsync(cmd);
        return result.IsFailure
            ? ApplicationResult<object?>.Failure([.. result.Errors])
            : ApplicationResult<object?>.Success(Data: null);
    }

    public async Task<ApplicationResult<MovementMatchOutput?>> FindMatchingMovementAsync(
        AccountId accountId, decimal amount, DateOnly dueDate, Guid subCategoryId, CancellationToken cancellationToken)
    {
        var match = await queries.FindMatchingExpenseMovementAsync(accountId, amount, dueDate, subCategoryId, cancellationToken);
        if (match is null)
        {
            return ApplicationResult<MovementMatchOutput?>.Success(Data: null);
        }

        return ApplicationResult<MovementMatchOutput?>.Success(
            Data: new MovementMatchOutput(
                match.Id.Value,
                match.Name,
                match.Value,
                DateOnly.FromDateTime(match.Date),
                match.CreatedByUserId == Guid.Empty ? null : match.CreatedByUserId));
    }

    public async Task<ApplicationResult<PlanningTransferOutput?>> CreateInvestmentTransferAsync(
        AccountId accountId, PlanningTransferInput input, ApplicationUser user, CancellationToken cancellationToken)
    {
        var kind = ParseInvestmentDirection(input.Direction);
        if (kind is null)
        {
            return ApplicationResult<PlanningTransferOutput?>.Failure(
                [new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Direction must be deposit or withdrawal.", "direction")]);
        }

        if (input.Amount <= 0 || decimal.Round(input.Amount, 2) != input.Amount)
        {
            return ApplicationResult<PlanningTransferOutput?>.Failure(
                [new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Amount must be greater than zero.", "amount")]);
        }

        if (input.Date.Date > DateTime.UtcNow.Date.AddDays(1))
        {
            return ApplicationResult<PlanningTransferOutput?>.Failure(
                [new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Transfer date cannot be in the future.", "date")]);
        }

        // Idempotent retry by TransferId
        if (input.TransferId is { } idempotentId && idempotentId != Guid.Empty)
        {
            var existing = await queries.GetMovementForPlanningAsync(accountId, idempotentId, cancellationToken);
            if (existing is not null && existing.IsInvestmentTransfer)
            {
                return ApplicationResult<PlanningTransferOutput?>.Success(
                    Data: new PlanningTransferOutput(existing.Id.Value, existing.PaymentMethodId.Value));
            }
        }

        var pmId = await ResolveTransferPaymentMethodAsync(accountId, input.PaymentMethodId, cancellationToken);
        if (pmId is null)
        {
            return ApplicationResult<PlanningTransferOutput?>.Failure(
                [new ErrorModel((int)AccountErrorCode.NoActivePaymentMethod, "A valid non-credit payment method is required.", "paymentMethodId")]);
        }

        var title = string.IsNullOrWhiteSpace(input.Name)
            ? (kind == TransferKind.InvestmentDeposit ? "Investment deposit" : "Investment withdrawal")
            : input.Name.Trim();

        var data = new MovementData(
            Date: input.Date,
            Name: title,
            Description: null,
            Value: input.Amount,
            Status: MovementStatus.Accomplished,
            SubCategoryId: null,
            Lines: null,
            PaymentMethodId: PaymentMethodId.Load(pmId.Value))
        {
            Type = Domain.MovementTypes.MovementType.Transfer,
            TransferKind = kind,
            AssetId = input.BrokerId == Guid.Empty ? null : input.BrokerId,
            AssetRole = input.BrokerId == Guid.Empty ? null : AssetMovementRole.Contribution,
        };

        var movementId = input.TransferId is { } requestedId && requestedId != Guid.Empty
            ? FinancialMovementId.Load(requestedId)
            : FinancialMovementId.New();

        var cmd = new AddFinancialMovementCommand(accountId, data, user, cancellationToken)
        {
            FinancialMovementId = movementId,
            Origin = MovementOrigin.Manual,
            OriginDetail = "InvestmentTransfer",
        };

        var result = await movementCommands.AddAsync(cmd);
        if (result.IsFailure || result.Data is null)
        {
            return ApplicationResult<PlanningTransferOutput?>.Failure([.. result.Errors]);
        }

        return ApplicationResult<PlanningTransferOutput?>.Success(
            Data: new PlanningTransferOutput(result.Data.Id, pmId.Value));
    }

    public async Task<ApplicationResult<PlanningTransferOutput?>> UpdateInvestmentTransferAsync(
        AccountId accountId, Guid transferId, PlanningTransferInput input, ApplicationUser user, CancellationToken cancellationToken)
    {
        var movement = await queries.GetMovementForPlanningAsync(accountId, transferId, cancellationToken);
        if (movement is null || !movement.IsInvestmentTransfer)
        {
            return ApplicationResult<PlanningTransferOutput?>.Failure(
                [new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Investment transfer not found.", "transferId")]);
        }

        if (input.Amount <= 0 || decimal.Round(input.Amount, 2) != input.Amount)
        {
            return ApplicationResult<PlanningTransferOutput?>.Failure(
                [new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Amount must be greater than zero.", "amount")]);
        }

        if (input.Date.Date > DateTime.UtcNow.Date.AddDays(1))
        {
            return ApplicationResult<PlanningTransferOutput?>.Failure(
                [new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Transfer date cannot be in the future.", "date")]);
        }

        Guid pmGuid = movement.PaymentMethodId.Value;
        if (input.PaymentMethodId is { } requestedPm && requestedPm != Guid.Empty && requestedPm != pmGuid)
        {
            var valid = await queries.IsActiveNonCreditPaymentMethodAsync(accountId, requestedPm, cancellationToken);
            if (!valid)
            {
                return ApplicationResult<PlanningTransferOutput?>.Failure(
                    [new ErrorModel((int)AccountErrorCode.NoActivePaymentMethod, "A valid non-credit payment method is required.", "paymentMethodId")]);
            }
            pmGuid = requestedPm;
        }

        var data = new MovementData(
            Date: input.Date,
            Name: string.IsNullOrWhiteSpace(input.Name) ? movement.Name : input.Name.Trim(),
            Description: movement.Description,
            Value: input.Amount,
            Status: MovementStatus.Accomplished,
            SubCategoryId: null,
            Lines: null,
            PaymentMethodId: PaymentMethodId.Load(pmGuid))
        {
            Type = Domain.MovementTypes.MovementType.Transfer,
            TransferKind = movement.TransferKind,
            AssetId = movement.AssetId,
            AssetRole = movement.AssetRole,
        };

        var cmd = new EditFinancialMovementCommand(accountId, FinancialMovementId.Load(transferId), data, user, cancellationToken)
        {
            OriginDetail = "InvestmentTransfer",
        };

        var result = await movementCommands.EditAsync(cmd);
        if (result.IsFailure)
        {
            return ApplicationResult<PlanningTransferOutput?>.Failure([.. result.Errors]);
        }

        return ApplicationResult<PlanningTransferOutput?>.Success(Data: new PlanningTransferOutput(transferId, pmGuid));
    }

    public async Task<ApplicationResult<object?>> DeleteInvestmentTransferAsync(
        AccountId accountId, Guid transferId, ApplicationUser user, CancellationToken cancellationToken)
    {
        var movement = await queries.GetMovementForPlanningAsync(accountId, transferId, cancellationToken);
        if (movement is null)
        {
            // Idempotent delete
            return ApplicationResult<object?>.Success(Data: null);
        }

        if (!movement.IsInvestmentTransfer)
        {
            return ApplicationResult<object?>.Failure(
                [new ErrorModel((int)AccountErrorCode.CategoryLinkInvalid, "Movement is not an investment transfer.", "transferId")]);
        }

        var cmd = new DeleteFinancialMovementCommand(accountId, FinancialMovementId.Load(transferId), user, cancellationToken);
        var result = await movementCommands.DeleteAsync(cmd);
        return result.IsFailure
            ? ApplicationResult<object?>.Failure([.. result.Errors])
            : ApplicationResult<object?>.Success(Data: null);
    }

    private static TransferKind? ParseInvestmentDirection(string? direction) => direction?.Trim().ToLowerInvariant() switch
    {
        "deposit" => TransferKind.InvestmentDeposit,
        "withdrawal" => TransferKind.InvestmentWithdrawal,
        _ => null,
    };

    private async Task<Guid?> ResolveTransferPaymentMethodAsync(AccountId accountId, Guid? requested, CancellationToken cancellationToken)
    {
        if (requested is { } id && id != Guid.Empty)
        {
            return await queries.IsActiveNonCreditPaymentMethodAsync(accountId, id, cancellationToken) ? id : null;
        }
        return await queries.GetFirstActiveNonCreditPaymentMethodIdAsync(accountId, cancellationToken);
    }

    public async Task ClearAssetLinksAsync(AccountId accountId, Guid assetId, CancellationToken cancellationToken)
    {
        await linksRepository.RemoveByAssetIdAsync(accountId, assetId, cancellationToken);
        await queries.ClearAssetReferencesAsync(accountId, assetId, cancellationToken);
    }

    public async Task ClearGoalLinksAsync(AccountId accountId, Guid goalId, CancellationToken cancellationToken)
    {
        await linksRepository.RemoveByGoalIdAsync(accountId, goalId, cancellationToken);
        await queries.ClearGoalReferencesAsync(accountId, goalId, cancellationToken);
    }
}
