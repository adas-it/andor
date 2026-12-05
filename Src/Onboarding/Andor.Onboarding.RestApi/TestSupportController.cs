using System.Net.Mime;
using Andor.Foundation.Api;
using Andor.Onboarding.Domain.Repositories;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Onboarding.RestApi;

/// <summary>The current sign-up code of a test e-mail: <c>{ "code": "123456" }</c>.</summary>
public record SignupCodeOutput(string Code);

/// <summary>
/// Test support for the e2e suite (see <see cref="TestSupportAttribute"/>): the sign-up code only goes out by e-mail, so the
/// suite reads it here and then runs the real verify step. Anonymous, like the sign-up flow it serves.
/// </summary>
[ApiController]
[ApiVersion("1.0")]
[AllowAnonymous]
[TestSupport]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("v{version:apiVersion}/test-support")]
[Produces(MediaTypeNames.Application.Json)]
public class TestSupportController(ICommandsSignupRequestRepository signups) : ControllerBase
{
    [HttpGet("signup-code")]
    [ProducesResponseType(typeof(SignupCodeOutput), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SignupCode([FromQuery] string? email, CancellationToken cancellationToken)
    {
        if (!TestSupportAttribute.IsTestEmail(email))
        {
            return BadRequest();
        }

        var signup = await signups.GetByEmailAsync(email!.Trim(), cancellationToken);
        if (signup is null || signup.IsVerified)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-store";
        return Ok(new SignupCodeOutput(signup.VerificationCode.Value));
    }
}
