using Andor.Authorizations.Domain.Permissions;
using System.Net.Mime;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Application.Invites;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Invites;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}/invites")]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
public class InvitesController(IAccountCommandsService commandsService,
    IAccountQueriesService queriesService,
    ICurrentUserService currentUserService,
    IInviteService inviteService) : BaseController
{
    /// <summary>The caller's login e-mail (the "email" claim of the access token).</summary>
    internal static string? EmailOf(System.Security.Claims.ClaimsPrincipal user)
        => user.FindFirst("email")?.Value ?? user.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

    [HttpPost]
    [Authorize(Policy = AccountOperations.MembersInvite)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> CreateInvite(
        [FromRoute] Guid accountId,
        [FromBody] InviteInput input,
        CancellationToken cancellationToken
    )
    {
        PermissionType permission;
        try
        {
            permission = PermissionType.GetByKey<PermissionType>(input.PermissionKey);
        }
        catch (InvalidOperationException)
        {
            return UnprocessableEntity();
        }

        var currentUser = currentUserService.GetCurrentUser();
        var message = input.Message?.Trim();
        if (message?.Length > InviteInput.MessageMaxLength)
        {
            return UnprocessableEntity();
        }

        if (!string.IsNullOrWhiteSpace(input.Email)
            && await inviteService.IsMemberEmailAsync(accountId, input.Email, cancellationToken))
        {
            var refused = ApplicationResult<AccountOutput?>.Success();
            refused.AddError(AccountErrors.InviteExistingMember());
            return Result(refused);
        }

        var notice = await inviteService.NoticeAsync(currentUser.UserId, EmailOf(User), cancellationToken) with
        {
            Message = string.IsNullOrEmpty(message) ? null : message,
        };

        ApplicationResult<AccountOutput?> output;

        if (!string.IsNullOrWhiteSpace(input.Email))
        {
            var command = new InviteMemberByEmailCommand(
                AccountId.Load(accountId),
                new Email(input.Email.Trim().ToLowerInvariant()),
                permission,
                currentUser,
                cancellationToken,
                notice);

            output = await commandsService.InviteMemberByEmailAsync(command);
        }
        else if (input.UserId.HasValue)
        {
            var command = new InviteMemberByUserCommand(
                AccountId.Load(accountId),
                UserId.Load(input.UserId.Value),
                permission,
                currentUser,
                cancellationToken,
                notice);

            output = await commandsService.InviteMemberByUserAsync(command);
        }
        else
        {
            return UnprocessableEntity();
        }

        return Result(output);
    }

    [HttpGet]
    [Authorize(Policy = AccountOperations.MembersView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<Andor.Accounts.Contracts.Invites.Responses.ListInviteOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ListInvites(
        [FromRoute] Guid accountId,
        CancellationToken cancellationToken
    )
    {
        var output = await queriesService.GetInvitesAsync(AccountId.Load(accountId), cancellationToken);

        return Result(output);
    }

    /// <summary>
    /// "Reenviar": a new link (the previous one stops working) valid for 7 more days, and the e-mail/In-app notice again.
    /// For pending and expired invites; an expired invite needs a free seat of the plan again. Answers the invite.
    /// </summary>
    [HttpPost("{inviteId:guid}/resend")]
    [Authorize(Policy = AccountOperations.MembersInvite)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<Andor.Accounts.Contracts.Invites.Responses.InviteOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResendInvite(
        [FromRoute] Guid accountId,
        [FromRoute] Guid inviteId,
        CancellationToken cancellationToken
    )
    {
        var currentUser = currentUserService.GetCurrentUser();
        var notice = await inviteService.NoticeAsync(currentUser.UserId, EmailOf(User), cancellationToken);

        var output = await commandsService.ResendInviteAsync(new ResendInviteCommand(
            AccountId.Load(accountId),
            InviteId.Load(inviteId),
            currentUser,
            cancellationToken,
            notice));

        return Result(output);
    }

    /// <summary>
    /// "Copy link": a new link for a pending or expired invite, for the inviter to send. Nothing is e-mailed and the
    /// previous link stops working.
    /// </summary>
    [HttpPost("{inviteId:guid}/link")]
    [Authorize(Policy = AccountOperations.MembersInvite)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<InviteLinkOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> InviteLink(
        [FromRoute] Guid accountId,
        [FromRoute] Guid inviteId,
        CancellationToken cancellationToken
    )
    {
        var currentUser = currentUserService.GetCurrentUser();
        var links = await inviteService.NoticeAsync(currentUser.UserId, EmailOf(User), cancellationToken);
        string? token = null;

        var output = await commandsService.ResendInviteAsync(new ResendInviteCommand(
            AccountId.Load(accountId),
            InviteId.Load(inviteId),
            currentUser,
            cancellationToken,
            TokenIssued: issued => token = issued));

        if (!output.IsSuccess || token is null)
        {
            return Result(output);
        }

        return Result(ApplicationResult<InviteLinkOutput>.Success(
            Data: new InviteLinkOutput($"{links.JoinUrl!.TrimEnd('/')}?token={token}")));
    }

    [HttpPost("{inviteId:guid}/answer")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<AccountOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> AnswerInvite(
        [FromRoute] Guid accountId,
        [FromRoute] Guid inviteId,
        [FromBody] AnswerInviteInput input,
        CancellationToken cancellationToken
    )
    {
        var command = new AnswerInviteCommand(
            AccountId.Load(accountId),
            InviteId.Load(inviteId),
            input.Accept,
            currentUserService.GetCurrentUser(),
            cancellationToken,
            EmailOf(User));

        var output = await commandsService.AnswerInviteAsync(command);

        // Declining does not make the caller a member: answer without the account's data.
        if (!input.Accept && output.IsSuccess)
        {
            return NoContent();
        }

        return Result(output);
    }
}
