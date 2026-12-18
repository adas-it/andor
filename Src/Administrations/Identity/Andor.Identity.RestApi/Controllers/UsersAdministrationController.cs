namespace Andor.Identity.RestApi.Controllers;

using System.Diagnostics;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using static OpenIddict.Abstractions.OpenIddictConstants;

/// <summary>Local user administration for the administration portal (scope <c>users.admin</c>, administrator groups).</summary>
[ApiController]
[Route("v1/users")]
[Authorize(Policy = AdministrationApi.Policy)]
public sealed class UsersAdministrationController(
    AccountService accounts, UsersQuery query, UserGroupService groups, IAuditEventPublisher audit) : ControllerBase
{
    [HttpGet("search")]
    public async Task<ActionResult<DefaultResponse<UsersListResponse>>> Search(
        [FromQuery] UsersListRequest request, CancellationToken cancellationToken)
        => Ok(AdministrationApi.Envelope(await query.SearchAsync(request, cancellationToken)));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateLocalUserRequest request, CancellationToken cancellationToken)
    {
        // Creating an account directly in an administrator group is an elevation: it needs a DB-verified administrator.
        if (accounts.Options.IsAdministratorGroup(request.GroupId)
            && !await groups.IsAdministratorAsync(AdministrationApi.ActorId(User), cancellationToken))
        {
            var denied = new AccountResult(AccountOutcome.Forbidden, [AccountErrors.GroupManagementForbidden]);
            await audit.PublishResultAsync(
                AuditCategories.Account, AuditActions.UserCreated, denied, AdministrationApi.ActorId(User),
                AuditTargets.User, targetName: request.UserName, details: $"group={request.GroupId}",
                cancellationToken: cancellationToken);
            return AdministrationApi.Failure(this, denied);
        }

        var (result, user) = await accounts.CreateUserAsync(
            request.FullName, request.UserName, request.Email, request.Description, request.GroupId, request.Password,
            request.Enabled, request.MustChangePassword, cancellationToken);
        await audit.PublishResultAsync(
            AuditCategories.Account, AuditActions.UserCreated, result, AdministrationApi.ActorId(User),
            AuditTargets.User, user?.Id.ToString("D"), user?.UserName ?? request.UserName, $"group={request.GroupId}",
            cancellationToken);
        if (!result.Succeeded || user is null)
            return AdministrationApi.Failure(this, result);

        var response = new CreateLocalUserResponse(
            user.Id, user.FullName!, user.UserName, user.Email!, user.Group, user.Enabled, user.MustChangePassword);
        return StatusCode(StatusCodes.Status201Created, AdministrationApi.Envelope(response));
    }

    [HttpPatch("{id:guid}/password")]
    public async Task<IActionResult> ResetPassword(
        Guid id, [FromBody] ResetLocalUserPasswordRequest request, CancellationToken cancellationToken)
        => await AuditedAsync(
            AuditActions.UserPasswordReset, id, await accounts.ResetPasswordAsync(id, request.Password, request.MustChangePassword, cancellationToken), cancellationToken);

    [HttpPatch("{id:guid}/disable")]
    public async Task<IActionResult> Disable(Guid id, CancellationToken cancellationToken)
    {
        return await AuditedAsync(
            AuditActions.UserDisabled, id, await accounts.DisableAsync(id, AdministrationApi.ActorId(User), cancellationToken), cancellationToken);
    }

    [HttpPatch("{id:guid}/enable")]
    public async Task<IActionResult> Enable(Guid id, CancellationToken cancellationToken)
        => await AuditedAsync(AuditActions.UserEnabled, id, await accounts.EnableAsync(id, cancellationToken), cancellationToken);

    [HttpPatch("{id:guid}/unlock")]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken cancellationToken)
        => await AuditedAsync(AuditActions.UserUnlocked, id, await accounts.UnlockAsync(id, cancellationToken), cancellationToken);

    [HttpPatch("{id:guid}/mfa/reset")]
    public async Task<IActionResult> ResetMfa(Guid id, CancellationToken cancellationToken)
        => await AuditedAsync(AuditActions.UserMfaReset, id, await accounts.ResetMfaAsync(id, cancellationToken), cancellationToken);

    private async Task<IActionResult> AuditedAsync(string action, Guid userId, AccountResult result, CancellationToken cancellationToken)
    {
        await audit.PublishResultAsync(
            AuditCategories.Account, action, result, AdministrationApi.ActorId(User),
            AuditTargets.User, userId.ToString("D"), cancellationToken: cancellationToken);
        return AdministrationApi.NoContentOrFailure(this, result);
    }
}

/// <summary>Shared authorization policy and response envelope of the administration API.</summary>
public static class AdministrationApi
{
    public const string Policy = "UsersAdministration";
    public const string Scope = "users.admin";

    /// <summary>The account id (<c>sub</c>) of the caller, or <see cref="Guid.Empty"/> when absent or not an account.</summary>
    public static Guid ActorId(System.Security.Claims.ClaimsPrincipal user)
        => Guid.TryParse(user.FindFirst(Claims.Subject)?.Value, out var id) ? id : Guid.Empty;

    public static DefaultResponse<T> Envelope<T>(T data, IReadOnlyList<ResponseMessage>? errors = null)
        => new() { Data = data, TraceId = Activity.Current?.TraceId.ToString(), Errors = errors ?? [] };

    public static IActionResult NoContentOrFailure(ControllerBase controller, AccountResult result)
        => result.Succeeded ? controller.NoContent() : Failure(controller, result);

    public static IActionResult Failure(ControllerBase controller, AccountResult result)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(result);
        var body = Envelope<object?>(null, result.Errors.Select(code => new ResponseMessage(code, code, null)).ToArray());
        var status = result.Outcome switch
        {
            AccountOutcome.NotFound => StatusCodes.Status404NotFound,
            AccountOutcome.Conflict => StatusCodes.Status409Conflict,
            AccountOutcome.Forbidden => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status400BadRequest,
        };
        return controller.StatusCode(status, body);
    }
}
