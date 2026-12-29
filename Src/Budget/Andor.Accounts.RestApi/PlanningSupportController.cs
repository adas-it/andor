using System.Net.Mime;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Planning;
using Andor.Accounts.Contracts.Planning;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authentication.Jwt;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

/// <summary>
/// Endpoints called by the Assets, Goals, and Tasks microservices with the caller's Bearer token to check account
/// membership/permissions, read movement aggregates by AssetId/GoalId, and create expected movements from tasks.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}/planning")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class PlanningSupportController(
    IMemberPermissions permissions,
    IAccountQueriesRepository accounts,
    IEntitlementService entitlements,
    IPlanningSupportService planning,
    ICurrentUserService currentUser) : BaseController
{
    /// <summary>
    /// Called by Assets, Goals, and Tasks with the caller's token. Answers isMember=false (200) to non-members so the
    /// calling service can return 403 cleanly.
    /// </summary>
    [AllowMcpToken]
    [HttpGet("~/v{version:apiVersion}/account/{accountId:guid}/planning-access")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<PlanningAccessOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> PlanningAccess([FromRoute] Guid accountId, CancellationToken cancellationToken)
    {
        var userId = currentUser.GetCurrentUser().UserId;
        if (await permissions.AccessAsync(accountId, userId, cancellationToken) is null)
        {
            return Result(ApplicationResult<PlanningAccessOutput?>.Success(
                Data: new PlanningAccessOutput(false, false, false, Guid.Empty, "BRL")));
        }

        var canView = await permissions.HasAsync(accountId, userId, AccountPermissions.Budgets.View, cancellationToken);
        var canEdit = canView && await permissions.HasAsync(accountId, userId, AccountPermissions.Budgets.Edit, cancellationToken);
        var account = await accounts.GetPartialAsync(AccountId.Load(accountId), AccountParts.Currency, cancellationToken);
        var billingOwner = account?.BillingOwnerUserId ?? Guid.Empty;
        var currency = account?.Currency?.Iso ?? "BRL";

        int? assetsMax = null;
        int? goalsMax = null;
        int? tasksMax = null;
        if (billingOwner != Guid.Empty)
        {
            var effective = await entitlements.GetForBillingOwnerAsync(billingOwner, cancellationToken);
            assetsMax = ToNullableInt(effective.EnforceableLimit(EntitlementCatalog.Limits.AssetsMax));
            goalsMax = ToNullableInt(effective.EnforceableLimit(EntitlementCatalog.Limits.GoalsMax));
            tasksMax = ToNullableInt(effective.EnforceableLimit(EntitlementCatalog.Limits.TasksMax));
        }

        return Result(ApplicationResult<PlanningAccessOutput?>.Success(
            Data: new PlanningAccessOutput(true, canView, canEdit, billingOwner, currency, assetsMax, goalsMax, tasksMax)));
    }

    /// <summary>Called by Tasks before a task is assigned to someone: they must be a member of the account.</summary>
    [HttpGet("members/{memberId:guid}")]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<PlanningMemberOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> IsMember([FromRoute] Guid accountId, [FromRoute] Guid memberId, CancellationToken cancellationToken)
        => Result(ApplicationResult<PlanningMemberOutput?>.Success(
            Data: new PlanningMemberOutput(await permissions.AccessAsync(accountId, memberId, cancellationToken) is not null)));

    private static int? ToNullableInt(LimitValue? limit)
        => limit?.Max is { } max ? (int)max : null;

    /// <summary>Batch movement totals for a list of AssetIds (since each asset's ValueDate and within the given year).</summary>
    [AllowMcpToken]
    [HttpPost("asset-movements")]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<AssetMovementsSummaryOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AssetMovements(
        [FromRoute] Guid accountId,
        [FromBody] AssetMovementsQueryInput input,
        CancellationToken cancellationToken)
        => Result(await planning.GetAssetMovementSummariesAsync(AccountId.Load(accountId), input, cancellationToken));

    /// <summary>List all movements linked to a specific AssetId.</summary>
    [HttpGet("asset-movements/{assetId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetLinkedMovementsOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AssetLinkedMovements(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        CancellationToken cancellationToken)
        => Result(await planning.GetAssetLinkedMovementsAsync(AccountId.Load(accountId), assetId, cancellationToken));

    /// <summary>Bulk-link existing movements to an Asset with a specific role.</summary>
    [HttpPost("asset-movements/{assetId:guid}/link")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetLinkBatchOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> LinkAssetMovements(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromBody] LinkAssetMovementsInput input,
        CancellationToken cancellationToken)
        => Result(await planning.LinkMovementsToAssetAsync(AccountId.Load(accountId), assetId, input, cancellationToken));

    /// <summary>Bulk-unlink movements from an Asset.</summary>
    [HttpPost("asset-movements/{assetId:guid}/unlink")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AssetLinkBatchOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UnlinkAssetMovements(
        [FromRoute] Guid accountId,
        [FromRoute] Guid assetId,
        [FromBody] UnlinkAssetMovementsInput input,
        CancellationToken cancellationToken)
        => Result(await planning.UnlinkMovementsFromAssetAsync(AccountId.Load(accountId), assetId, input, cancellationToken));

    /// <summary>Search recent movements across months to link to an Asset or Goal.</summary>
    [HttpGet("movements-search")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<Andor.Accounts.Contracts.FinancialMovements.Response.FinancialMovementOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> SearchMovements(
        [FromRoute] Guid accountId,
        [FromQuery] string? q = null,
        [FromQuery] int? year = null,
        [FromQuery] int? month = null,
        [FromQuery] bool unlinkedOnly = false,
        CancellationToken cancellationToken = default)
        => Result(await planning.SearchMovementsForPlanningAsync(AccountId.Load(accountId), q, year, month, unlinkedOnly, cancellationToken));

    /// <summary>Total and list of movements linked to a GoalId.</summary>
    [AllowMcpToken]
    [HttpGet("goal-movements/{goalId:guid}")]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<GoalMovementsSummaryOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GoalMovements(
        [FromRoute] Guid accountId,
        [FromRoute] Guid goalId,
        CancellationToken cancellationToken)
        => Result(await planning.GetGoalMovementsSummaryAsync(AccountId.Load(accountId), goalId, cancellationToken));

    /// <summary>Creates an Expected (or Accomplished when paid=true) financial movement on behalf of a Task.</summary>
    [AllowMcpToken(Changes = true)]
    [HttpPost("expected-movement")]
    [Authorize(Policy = AccountOperations.BudgetsEdit)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<CreateExpectedMovementFromTaskOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateExpectedMovement(
        [FromRoute] Guid accountId,
        [FromBody] CreateExpectedMovementFromTaskInput input,
        CancellationToken cancellationToken)
        => Result(await planning.CreateExpectedMovementFromTaskAsync(
            AccountId.Load(accountId), input, currentUser.GetCurrentUser(), cancellationToken));

    /// <summary>Updates a task-owned financial movement.</summary>
    [HttpPut("expected-movement/{movementId:guid}")]
    [Authorize(Policy = AccountOperations.BudgetsEdit)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateExpectedMovement(
        [FromRoute] Guid accountId,
        [FromRoute] Guid movementId,
        [FromBody] UpdateExpectedMovementFromTaskInput input,
        CancellationToken cancellationToken)
        => Result(await planning.UpdateExpectedMovementFromTaskAsync(
            AccountId.Load(accountId), movementId, input, currentUser.GetCurrentUser(), cancellationToken));

    /// <summary>Realizes a task's planned movement or links an existing accomplished movement to the task.</summary>
    [AllowMcpToken(Changes = true)]
    [HttpPost("expected-movement/{movementId:guid}/realize")]
    [Authorize(Policy = AccountOperations.BudgetsEdit)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RealizeExpectedMovement(
        [FromRoute] Guid accountId,
        [FromRoute] Guid movementId,
        [FromBody] RealizeExpectedMovementInput input,
        CancellationToken cancellationToken)
        => Result(await planning.RealizeExpectedMovementAsync(
            AccountId.Load(accountId), movementId, input, currentUser.GetCurrentUser(), cancellationToken));

    /// <summary>Reverts a task payment back to Expected (or unlinks an existing movement).</summary>
    [HttpPost("expected-movement/{movementId:guid}/revert")]
    [Authorize(Policy = AccountOperations.BudgetsEdit)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> RevertExpectedMovement(
        [FromRoute] Guid accountId,
        [FromRoute] Guid movementId,
        [FromBody] RevertExpectedMovementInput input,
        CancellationToken cancellationToken)
        => Result(await planning.RevertExpectedMovementAsync(
            AccountId.Load(accountId), movementId, input, currentUser.GetCurrentUser(), cancellationToken));

    /// <summary>Deletes a task-owned financial movement.</summary>
    [HttpDelete("expected-movement/{movementId:guid}")]
    [Authorize(Policy = AccountOperations.BudgetsEdit)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteExpectedMovement(
        [FromRoute] Guid accountId,
        [FromRoute] Guid movementId,
        CancellationToken cancellationToken)
        => Result(await planning.DeleteExpectedMovementAsync(
            AccountId.Load(accountId), movementId, currentUser.GetCurrentUser(), cancellationToken));

    /// <summary>Finds the closest unlinked accomplished expense matching a task's subcategory, amount, and due date.</summary>
    [HttpGet("movement-match")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<MovementMatchOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> MatchMovement(
        [FromRoute] Guid accountId,
        [FromQuery] decimal amount,
        [FromQuery] DateOnly date,
        [FromQuery] Guid subCategoryId,
        CancellationToken cancellationToken)
        => Result(await planning.FindMatchingMovementAsync(
            AccountId.Load(accountId), amount, date, subCategoryId, cancellationToken));

    /// <summary>Creates an idempotent investment transfer (deposit or withdrawal) movement for a broker.</summary>
    [HttpPost("transfers")]
    [Authorize(Policy = AccountOperations.TransactionsCreate)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<PlanningTransferOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateTransfer(
        [FromRoute] Guid accountId,
        [FromBody] PlanningTransferInput input,
        CancellationToken cancellationToken)
        => Result(await planning.CreateInvestmentTransferAsync(
            AccountId.Load(accountId), input, currentUser.GetCurrentUser(), cancellationToken));

    /// <summary>Updates an investment transfer movement (amount, date, payment method, name).</summary>
    [HttpPut("transfers/{transferId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsEdit)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<PlanningTransferOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateTransfer(
        [FromRoute] Guid accountId,
        [FromRoute] Guid transferId,
        [FromBody] PlanningTransferInput input,
        CancellationToken cancellationToken)
        => Result(await planning.UpdateInvestmentTransferAsync(
            AccountId.Load(accountId), transferId, input, currentUser.GetCurrentUser(), cancellationToken));

    /// <summary>Idempotently deletes an investment transfer movement.</summary>
    [HttpDelete("transfers/{transferId:guid}")]
    [Authorize(Policy = AccountOperations.TransactionsDelete)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> DeleteTransfer(
        [FromRoute] Guid accountId,
        [FromRoute] Guid transferId,
        CancellationToken cancellationToken)
        => Result(await planning.DeleteInvestmentTransferAsync(
            AccountId.Load(accountId), transferId, currentUser.GetCurrentUser(), cancellationToken));
}
