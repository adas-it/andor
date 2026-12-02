using System.Net.Mime;
using Andor.Accounts.Application.Invites;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Authorizations.Domain;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

/// <summary>
/// The invitee's side: pending invites of the signed-in user, by user id or by the login e-mail. Answering goes
/// through <c>POST v1/account/{accountId}/invites/{inviteId}/answer</c>.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/invites")]
[Produces(MediaTypeNames.Application.Json)]
public class MyInvitesController(IInviteService inviteService, ICurrentUserService currentUserService) : BaseController
{
    [HttpGet("mine")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<IReadOnlyList<MyInviteOutput>>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Mine(CancellationToken cancellationToken)
    {
        var user = currentUserService.GetCurrentUser();
        var invites = await inviteService.MineAsync(user.UserId, InvitesController.EmailOf(User), cancellationToken);
        return Result(ApplicationResult<IReadOnlyList<MyInviteOutput>>.Success(Data: invites));
    }
}
