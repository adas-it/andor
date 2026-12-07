using System.Net.Mime;
using Andor.Authorizations.Domain;
using Andor.Communications.Application.Notifications;
using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Communications.RestApi;

public sealed record MarketingPreferenceBody(bool Marketing);

public sealed record UnsubscribeBody(string? Token, bool Marketing = false);

[ApiController]
[ApiVersion("1.0")]
[Authorize]
[Route("v{version:apiVersion}/preferences")]
[Produces(MediaTypeNames.Application.Json)]
public class PreferencesController(IMarketingPreferenceService preferences, ICurrentUserService currentUserService) : ControllerBase
{
    [HttpGet]
    [MapToApiVersion("1.0")]
    [ProducesResponseType(typeof(MarketingPreferenceBody), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
        => Ok(new MarketingPreferenceBody(await preferences.GetAsync(currentUserService.GetCurrentUser().UserId, cancellationToken)));

    [HttpPut]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetAsync([FromBody] MarketingPreferenceBody body, CancellationToken cancellationToken)
        => await preferences.SetAsync(currentUserService.GetCurrentUser().UserId, body.Marketing, cancellationToken)
            ? NoContent()
            : NotFound();

    /// <summary>The link at the end of an e-mail: no sign-in, the token is the proof. <c>marketing: true</c> undoes it.</summary>
    [HttpPost("unsubscribe")]
    [AllowAnonymous]
    [MapToApiVersion("1.0")]
    [Consumes(MediaTypeNames.Application.Json)]
    [RequestSizeLimit(1_024)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UnsubscribeAsync([FromBody] UnsubscribeBody body, CancellationToken cancellationToken)
        => await preferences.SetByTokenAsync(body.Token, body.Marketing, cancellationToken) ? NoContent() : NotFound();
}
