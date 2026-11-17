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
public sealed class UsersAdministrationController(AccountService accounts, UsersQuery query) : ControllerBase
{
    [HttpGet("search")]
    public async Task<ActionResult<DefaultResponse<UsersListResponse>>> Search(
        [FromQuery] UsersListRequest request, CancellationToken cancellationToken)
        => Ok(AdministrationApi.Envelope(await query.SearchAsync(request, cancellationToken)));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateLocalUserRequest request, CancellationToken cancellationToken)
    {
        var (result, user) = await accounts.CreateUserAsync(
            request.FullName, request.UserName, request.Email, request.Description, request.GroupId, request.Password,
            request.Enabled, request.MustChangePassword, cancellationToken);
        if (!result.Succeeded || user is null)
            return AdministrationApi.Failure(this, result);

        var response = new CreateLocalUserResponse(
            user.Id, user.FullName!, user.UserName, user.Email!, user.Group, user.Enabled, user.MustChangePassword);
        return StatusCode(StatusCodes.Status201Created, AdministrationApi.Envelope(response));
    }

    [HttpPatch("{id:guid}/password")]
    public async Task<IActionResult> ResetPassword(
        Guid id, [FromBody] ResetLocalUserPasswordRequest request, CancellationToken cancellationToken)
        => AdministrationApi.NoContentOrFailure(
            this, await accounts.ResetPasswordAsync(id, request.Password, request.MustChangePassword, cancellationToken));

    [HttpPatch("{id:guid}/disable")]
    public async Task<IActionResult> Disable(Guid id, CancellationToken cancellationToken)
    {
        _ = Guid.TryParse(User.FindFirst(Claims.Subject)?.Value, out var actorId);
        return AdministrationApi.NoContentOrFailure(this, await accounts.DisableAsync(id, actorId, cancellationToken));
    }

    [HttpPatch("{id:guid}/enable")]
    public async Task<IActionResult> Enable(Guid id, CancellationToken cancellationToken)
        => AdministrationApi.NoContentOrFailure(this, await accounts.EnableAsync(id, cancellationToken));

    [HttpPatch("{id:guid}/unlock")]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken cancellationToken)
        => AdministrationApi.NoContentOrFailure(this, await accounts.UnlockAsync(id, cancellationToken));

    [HttpPatch("{id:guid}/mfa/reset")]
    public async Task<IActionResult> ResetMfa(Guid id, CancellationToken cancellationToken)
        => AdministrationApi.NoContentOrFailure(this, await accounts.ResetMfaAsync(id, cancellationToken));
}

/// <summary>Shared authorization policy and response envelope of the administration API.</summary>
public static class AdministrationApi
{
    public const string Policy = "UsersAdministration";
    public const string Scope = "users.admin";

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
            _ => StatusCodes.Status400BadRequest,
        };
        return controller.StatusCode(status, body);
    }
}
