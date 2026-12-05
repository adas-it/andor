using System.Net.Mime;
using Andor.Authorizations.Domain;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Andor.Subscriptions.Application.Services;
using Andor.Subscriptions.Contracts.Requests;
using Andor.Subscriptions.Contracts.Responses;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Subscriptions.RestApi;

/// <summary>
/// Test support for the e2e suite (see <see cref="TestSupportAttribute"/>): puts the signed-in test user on a plan, as the
/// Admin Portal's manual grant does, because local plans cannot be bought (no Stripe prices). Only the caller's own
/// subscription, and only when the token's e-mail is an <c>@familybudget.test</c> address.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[Authorize]
[TestSupport]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("v{version:apiVersion}/test-support")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class TestSupportController(ISubscriptionService subscriptions, ICurrentUserService currentUser)
    : BaseController
{
    [HttpPut("me/plan")]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(typeof(DefaultResponse<EntitlementsOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> SetMyPlanAsync([FromBody] GrantSubscriptionInput input, CancellationToken cancellationToken)
    {
        if (!IsTestUser())
        {
            return Forbid();
        }

        var user = currentUser.GetCurrentUser();
        return Result(await subscriptions.GrantAsync(user.UserId, input, user, cancellationToken));
    }

    /// <summary>Ends the manual subscription, so the user is back on the default (free) plan.</summary>
    [HttpDelete("me/plan")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<EntitlementsOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ResetMyPlanAsync(CancellationToken cancellationToken)
    {
        if (!IsTestUser())
        {
            return Forbid();
        }

        var user = currentUser.GetCurrentUser();
        return Result(await subscriptions.CancelAsync(user.UserId, user, cancellationToken));
    }

    private bool IsTestUser()
        => currentUser.GetCurrentUser().IsAuthenticated && TestSupportAttribute.IsTestEmail(User.FindFirst("email")?.Value);
}
