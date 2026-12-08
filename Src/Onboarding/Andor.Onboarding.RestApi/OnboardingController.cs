using System.Net.Mime;
using Andor.Authorizations.Domain;
using Andor.Foundation.Api;
using Andor.Foundation.Contracts.Results;
using Andor.Onboarding.Application.Interfaces;
using Andor.Onboarding.Contracts.Requests;
using Andor.Onboarding.Contracts.Responses;
using Andor.Shared.Lookups;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Andor.Onboarding.RestApi;

// Intentionally the one public controller in the system: this is the pre-login,
// landing-page signup flow, so it must work with no JWT at all.
[ApiController]
[ApiVersion("1.0")]
[AllowAnonymous]
[Route("v{version:apiVersion}/[controller]")]
[Produces(MediaTypeNames.Application.Json)]
[Consumes(MediaTypeNames.Application.Json)]
public class OnboardingController(ISignupCommandsService commandsService,
    ICurrentUserService currentUserService) : BaseController
{
    [HttpPost("start")]
    [MapToApiVersion("1.0")]
    [EnableRateLimiting(SignupRateLimits.CodePolicy)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> StartAsync([FromBody] StartSignupInput input,
        CancellationToken cancellationToken)
    {
        var output = await commandsService.StartSignupAsync(input.Name, input.Email, input.PreferredLanguage,
            currentUserService.GetCurrentUser(), cancellationToken);

        return Result<object?>(output);
    }

    [HttpPost("verify")]
    [MapToApiVersion("1.0")]
    [EnableRateLimiting(SignupRateLimits.CodePolicy)]
    [ProducesResponseType(typeof(DefaultResponse<VerifySignupOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> VerifyAsync([FromBody] VerifySignupInput input,
        CancellationToken cancellationToken)
    {
        var output = await commandsService.VerifySignupAsync(input.Email, input.Code,
            input.PreferredLanguage, input.OptIn.Marketing, input.OptIn.TermsAndConditions,
            input.OptIn.PrivacyPolicy, currentUserService.GetCurrentUser(), cancellationToken, input.Country);

        Response.Headers.CacheControl = "no-store";
        return Result(output);
    }

    /// <summary>
    /// Sign-up from an invite link (Epic #278): the token proves the invited e-mail, so there is no code step. Answers the
    /// same one-time password ticket as <c>verify</c>. Rate-limited (per client at the edge, a global cap here); the token is never logged.
    /// </summary>
    [HttpPost("from-invite")]
    [MapToApiVersion("1.0")]
    [EnableRateLimiting(SignupRateLimits.FromInvitePolicy)]
    [RequestSizeLimit(8_192)]
    [ProducesResponseType(typeof(DefaultResponse<VerifySignupOutput>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> FromInviteAsync([FromBody] InviteSignupInput input, CancellationToken cancellationToken)
    {
        var output = await commandsService.SignupFromInviteAsync(input, currentUserService.GetCurrentUser(), cancellationToken);

        Response.Headers.CacheControl = "no-store";
        return Result(output);
    }

    [HttpGet("currency")]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DefaultResponse<object>), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetCurrenciesAsync(
        CancellationToken cancellationToken)
    {
        return Result<object?>(Currency.GetAll());
    }
}
