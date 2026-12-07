using System.Net.Mime;
using Andor.Accounts.Application;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Authorizations.Domain;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Accounts.RestApi;

[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/account/me")]
[Produces(MediaTypeNames.Application.Json)]
public class MyUserController(OwnUserDeactivation deactivation, ICurrentUserService currentUserService) : BaseController
{
    /// <summary>
    /// Blocks the caller's sign-in and keeps their data. Refused while their plan pays an account other people use.
    /// </summary>
    [HttpPost("deactivate")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Deactivate(CancellationToken cancellationToken)
    {
        var header = Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..] : header;
        var outcome = await deactivation.DeactivateAsync(currentUserService.GetCurrentUser().UserId, token, cancellationToken);

        return outcome switch
        {
            DeactivationOutcome.Done => NoContent(),
            DeactivationOutcome.PaysForOthers => Failure(AccountErrors.PaysForOtherMembers()),
            _ => Failure(AccountErrors.DeactivationRefused()),
        };
    }

    private IActionResult Failure(ErrorModel error)
    {
        var result = ApplicationResult<object>.Success();
        result.AddError(error);
        return Result(result);
    }
}
