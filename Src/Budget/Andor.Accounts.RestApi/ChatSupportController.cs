using System.Net.Mime;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Interfaces;
using Andor.Authorizations.Domain;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

public record MovementSummariesInput(List<Guid> Ids);

public record ChatMemberOutput(string UserId, string Name, string Initials);

/// <summary>The caller's chat permissions in the account and its members (names come from the profile read model).</summary>
public record ChatAccessOutput(bool IsMember, bool CanView, bool CanWrite, List<ChatMemberOutput> Members);

/// <summary>What the Chat module and the chat screens read of the movements (spec chat-conta §1).</summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/{accountId:guid}/financial-movement")]
[Produces(MediaTypeNames.Application.Json)]
public class ChatSupportController(
    IMovementLookupService lookup,
    IMemberPermissions permissions,
    IAccountQueriesService accounts,
    ICurrentUserService currentUser) : BaseController
{
    /// <summary>
    /// Read by the Chat service with the caller's token: is the caller a member, may they read/write the chat, and who
    /// the members are. Answers <c>isMember=false</c> (200) to non-members, so the chat can tell 403 from a missing account.
    /// </summary>
    [HttpGet("~/v{version:apiVersion}/account/{accountId:guid}/chat-access")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<ChatAccessOutput>), StatusCodes.Status200OK)]
    public async Task<IActionResult> ChatAccess([FromRoute] Guid accountId, CancellationToken cancellationToken)
    {
        var userId = currentUser.GetCurrentUser().UserId;
        if (await permissions.AccessAsync(accountId, userId, cancellationToken) is null)
        {
            return Result(ApplicationResult<ChatAccessOutput?>.Success(Data: new ChatAccessOutput(false, false, false, [])));
        }

        var canView = await permissions.HasAsync(accountId, userId, AccountPermissions.Chat.View, cancellationToken);
        var canWrite = canView && await permissions.HasAsync(accountId, userId, AccountPermissions.Chat.Write, cancellationToken);
        var account = await accounts.GetByIdAsync(AccountId.Load(accountId), cancellationToken);
        var members = (account.Data?.Participants ?? [])
            .Select(p => new ChatMemberOutput(p.Id, p.Name ?? string.Empty, p.Initials ?? string.Empty))
            .ToList();
        return Result(ApplicationResult<ChatAccessOutput?>.Success(Data: new ChatAccessOutput(true, canView, canWrite, members)));
    }

    /// <summary>Movements by id (deleted ones included), in the list format. At most 100 ids.</summary>
    [HttpPost("summaries")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [Consumes(MediaTypeNames.Application.Json)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<FinancialMovementOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Summaries([FromRoute] Guid accountId, [FromBody] MovementSummariesInput input, CancellationToken cancellationToken)
        => Result(await lookup.SummariesAsync(AccountId.Load(accountId), input.Ids ?? [], cancellationToken));

    /// <summary>Recent movements to link in a chat message: last <c>days</c> (default 60), searched by name.</summary>
    [HttpGet("picker")]
    [Authorize(Policy = AccountOperations.TransactionsView)]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<List<FinancialMovementOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Picker([FromRoute] Guid accountId, CancellationToken cancellationToken, [FromQuery] string? q = null,
        [FromQuery] int days = 60)
        => Result(await lookup.PickerAsync(AccountId.Load(accountId), q, days, cancellationToken));
}
