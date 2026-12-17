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

    Task<ApplicationResult<GoalMovementsSummaryOutput?>> GetGoalMovementsSummaryAsync(
        AccountId accountId, Guid goalId, CancellationToken cancellationToken);

    Task<ApplicationResult<CreateExpectedMovementFromTaskOutput?>> CreateExpectedMovementFromTaskAsync(
        AccountId accountId, CreateExpectedMovementFromTaskInput input, ApplicationUser user, CancellationToken cancellationToken);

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

        var data = new MovementData(
            Date: input.DueDate,
            Name: input.Title,
            Description: null,
            Value: input.Amount,
            Status: MovementStatus.Expected,
            SubCategoryId: SubCategoryId.Load(input.SubCategoryId),
            Lines: null,
            PaymentMethodId: PaymentMethodId.Load(pmId.Value))
        {
            AssetId = input.AssetId,
            GoalId = input.GoalId,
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
