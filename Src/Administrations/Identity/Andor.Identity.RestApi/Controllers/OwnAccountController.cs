namespace Andor.Identity.RestApi.Controllers;

using Andor.Identity.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

/// <summary>
/// What a signed-in person does to their own sign-in. Called by Accounts with the person's token, after it checked
/// that no shared budget depends on them.
/// </summary>
[ApiController]
[Route("api/account")]
[Authorize(AuthenticationSchemes = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)]
public sealed class OwnAccountController(AccountService accounts) : ControllerBase
{
    [HttpPost("deactivate")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Deactivate(CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirst(Claims.Subject)?.Value, out var userId))
            return NotFound();

        var result = await accounts.DeactivateOwnAsync(userId, cancellationToken);
        return result.Outcome switch
        {
            AccountOutcome.Ok => NoContent(),
            AccountOutcome.Forbidden => StatusCode(StatusCodes.Status403Forbidden),
            _ => NotFound(),
        };
    }
}
