namespace Andor.Identity.Service.Controllers;

using Andor.Identity.Application;
using Andor.Identity.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

/// <summary>Starts sign-in with an enabled external identity provider.</summary>
[Route("account")]
public sealed class ExternalSignInController(ExternalSignInService externalSignIn, IConfiguration configuration) : Controller
{
    [HttpPost("external")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> External([FromForm] string? provider, [FromForm] string? returnUrl, CancellationToken cancellationToken)
    {
        var configured = ExternalProviders.Find(configuration, provider);
        if (configured is null || !await externalSignIn.IsEnabledAsync(configured.Key, cancellationToken))
            return NotFound();

        var properties = new AuthenticationProperties
        {
            RedirectUri = ExternalProviders.IsLocal(returnUrl) ? returnUrl : "/",
        };
        return Challenge(properties, ExternalProviders.Scheme(configured.Key));
    }
}
