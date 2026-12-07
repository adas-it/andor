using System.Net.Mime;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

/// <summary><c>PUT .../members/{userId}</c>: the new role key (1 Viewer, 2 Editor, 3 Owner).</summary>
public record ChangeMemberRoleInput(int? PermissionKey);

/// <summary>Members of the account settings modal (spec configuracoes-conta; BACKEND-PENDINGS §10/§11). Each change writes the history.</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}")]
[Produces(MediaTypeNames.Application.Json)]
public class MembersController(IAccountCommandsService commands, Andor.Accounts.Application.Queries.IAccountHistoryService history,
    ICurrentUserService currentUser) : BaseController
{
    /// <summary>
    /// The account's timeline (last 12 months): <c>kind</c> all | account | members | movements | categories, <c>memberId</c>,
    /// cursor <c>before</c> (the previous page's <c>nextCursor</c>). Texts follow <c>Accept-Language</c>.
    /// </summary>
    [HttpGet("history")]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountHistoryOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> History([FromRoute] Guid accountId, CancellationToken cancellationToken, [FromQuery] string? kind = null,
        [FromQuery] Guid? memberId = null, [FromQuery] string? before = null, [FromQuery] int take = 50)
        => Result(await history.GetAsync(accountId, kind, memberId, before, take, Request.Headers.AcceptLanguage.ToString(), cancellationToken));

    [HttpDelete("invites/{inviteId:guid}")]
    [Authorize(Policy = AccountOperations.MembersManage)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CancelInvite([FromRoute] Guid accountId, [FromRoute] Guid inviteId, CancellationToken cancellationToken)
        => Result(await commands.CancelInviteAsync(new CancelInviteCommand(AccountId.Load(accountId), InviteId.Load(inviteId),
            currentUser.GetCurrentUser(), cancellationToken)));

    [HttpPut("members/{userId:guid}")]
    [Authorize(Policy = AccountOperations.MembersManage)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ChangeRole([FromRoute] Guid accountId, [FromRoute] Guid userId, [FromBody] ChangeMemberRoleInput input,
        CancellationToken cancellationToken)
    {
        var role = (input.PermissionKey ?? 0) switch
        {
            1 => PermissionType.Viewer,
            2 => PermissionType.Editor,
            3 => PermissionType.Owner,
            _ => PermissionType.Undefined,
        };
        return Result(await commands.ChangeMemberRoleAsync(new ChangeMemberRoleCommand(AccountId.Load(accountId), userId, role,
            currentUser.GetCurrentUser(), cancellationToken)));
    }

    [HttpDelete("members/{userId:guid}")]
    [Authorize(Policy = AccountOperations.MembersManage)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Remove([FromRoute] Guid accountId, [FromRoute] Guid userId, CancellationToken cancellationToken)
        => Result(await commands.RemoveMemberAsync(new RemoveMemberCommand(AccountId.Load(accountId), userId, currentUser.GetCurrentUser(),
            cancellationToken)));

    /// <summary>
    /// Soft-deletes the account (<c>budgets.delete</c>, Owner by default). It then disappears from every member's list and
    /// any later request on it returns 404. The subscription belongs to the billing owner, not to the account, so it is kept.
    /// </summary>
    [HttpDelete]
    [Authorize(Policy = AccountOperations.BudgetsDelete)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Delete([FromRoute] Guid accountId, CancellationToken cancellationToken)
    {
        var result = await commands.DeleteAccountAsync(new DeleteAccountCommand(AccountId.Load(accountId), currentUser.GetCurrentUser(),
            cancellationToken));
        return result.IsSuccess ? NoContent() : Result(result);
    }

    /// <summary>Any member leaves the account, except its last Owner and the billing owner.</summary>
    [HttpPost("leave")]
    [Authorize(Policy = AccountOperations.BudgetsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Leave([FromRoute] Guid accountId, CancellationToken cancellationToken)
        => Result(await commands.LeaveAccountAsync(new LeaveAccountCommand(AccountId.Load(accountId), currentUser.GetCurrentUser(),
            cancellationToken)));
}
