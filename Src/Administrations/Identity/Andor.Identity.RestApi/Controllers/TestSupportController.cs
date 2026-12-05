namespace Andor.Identity.RestApi.Controllers;

using Andor.Foundation.Api;
using Andor.Identity.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Test support for the e2e suite (see <see cref="TestSupportAttribute"/>): disables a test user at the end of a test so
/// it can no longer sign in. Only <c>@familybudget.test</c> users; the account data is removed through the public API.
/// </summary>
[ApiController]
[AllowAnonymous]
[TestSupport]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("v1/test-support")]
public sealed class TestSupportController(AccountService accounts) : ControllerBase
{
    [HttpDelete("users")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DisableUser([FromQuery] string? email, CancellationToken cancellationToken)
    {
        if (!TestSupportAttribute.IsTestEmail(email))
        {
            return BadRequest();
        }

        var user = await accounts.FindByUserNameAsync(email!, cancellationToken);
        if (user is null)
        {
            return NotFound();
        }

        var result = await accounts.DisableAsync(user.Id, Guid.Empty, cancellationToken);
        return result.Succeeded ? NoContent() : Conflict(result.Errors);
    }
}
