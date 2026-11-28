using System.Net.Mime;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.Entitlements;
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

/// <summary>Policy names and scopes of the Budget administration endpoints.</summary>
public static class AccountsPolicies
{
    /// <summary>Admin Portal: scope <see cref="AdminScope"/> and a platform administrator group.</summary>
    public const string Admin = "accounts.admin";

    public const string AdminScope = "accounts.admin";
}

/// <summary>
/// What the signed-in user may do in one budget. The budget is named explicitly (<c>?accountId=</c>) and the caller
/// must be one of its members; the plan is the one of the budget's billing owner (ADR-0010).
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Route("v{version:apiVersion}/me")]
[Produces(MediaTypeNames.Application.Json)]
public class MyEntitlementsController(
    IEntitlementService entitlements,
    IPermissionService permissions,
    IAccountUsageQueries usage,
    TimeProvider clock) : BaseController
{
    [HttpGet("entitlements")]
    [MapToApiVersion("1.0")]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [ProducesResponseType(typeof(DefaultResponse<AccountEntitlementsOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAsync([FromQuery] Guid accountId, CancellationToken cancellationToken)
    {
        // Set by AccountOperationHandler once membership was checked for this accountId.
        var access = (AccountAccess)HttpContext.Items[AccountOperationHandler.AccessItemKey]!;
        var effective = await entitlements.GetForBillingOwnerAsync(access.BillingOwnerId, cancellationToken);
        var granted = await permissions.GetPermissionsAsync(access.Role, cancellationToken);
        var used = await usage.GetAsync(accountId, access.BillingOwnerId, clock.GetUtcNow().UtcDateTime, cancellationToken);

        var output = new AccountEntitlementsOutput(
            accountId,
            access.Role,
            AccountPermissions.All.Select(p => p.Key).Where(granted.Contains).ToList(),
            access.BillingOwnerId == access.UserId,
            new PlanSummaryOutput(effective.PlanCode, effective.PlanName),
            effective.Values.Where(v => v.Value is FeatureValue).ToDictionary(v => v.Key, v => ((FeatureValue)v.Value).Enabled),
            effective.Values.Where(v => v.Value is LimitValue).ToDictionary(v => v.Key, v => ((LimitValue)v.Value).Max),
            new Dictionary<string, long>
            {
                [EntitlementCatalog.Limits.BudgetsMax] = used.Budgets,
                [EntitlementCatalog.Limits.MembersMax] = used.Members,
                [EntitlementCatalog.Limits.CustomCategoriesMax] = used.CustomCategories,
                [EntitlementCatalog.Limits.MonthlyTransactionsMax] = used.TransactionsThisMonth,
            });

        return Result(ApplicationResult<AccountEntitlementsOutput?>.Success(Data: output));
    }
}

/// <summary>"Account roles" screen of the Admin Portal: role → permission matrix for every budget.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize(Policy = AccountsPolicies.Admin)]
[Route("v{version:apiVersion}/account-roles")]
[Produces(MediaTypeNames.Application.Json)]
public class AccountRolesController(IAccountRolesService roles, ICurrentUserService currentUser) : BaseController
{
    /// <summary>Optional display name of the administrator, URL-escaped by the Admin Portal.</summary>
    public const string ChangedByHeader = "X-Changed-By";

    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountRolesOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken) => Result(await roles.GetAsync(cancellationToken));

    [HttpPut("{role}")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<AccountRolesOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateAsync(string role, [FromBody] UpdateAccountRoleInput input,
        CancellationToken cancellationToken)
        => Result(await roles.UpdateAsync(role, input.Permissions ?? [], currentUser.GetCurrentUser().UserId, ChangedBy(),
            cancellationToken));

    [HttpGet("changes")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<AccountRoleChangeOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ChangesAsync([FromQuery] int take = 50, CancellationToken cancellationToken = default)
        => Result(ApplicationResult<IReadOnlyList<AccountRoleChangeOutput>?>.Success(
            Data: await roles.GetChangesAsync(take, cancellationToken)));

    private string? ChangedBy()
    {
        if (!Request.Headers.TryGetValue(ChangedByHeader, out var value) || value.Count == 0)
        {
            return null;
        }

        try { return Uri.UnescapeDataString(value.ToString()); }
        catch (UriFormatException) { return value.ToString(); }
    }
}
