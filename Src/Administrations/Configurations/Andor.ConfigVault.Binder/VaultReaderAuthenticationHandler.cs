using System.Security.Claims;
using System.Text.Encodings.Web;
using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Andor.ConfigVault.Binder;

/// <summary>Authenticates service reader tokens (<c>Authorization: Bearer cv1...</c>) over HTTPS only.</summary>
internal sealed partial class VaultReaderAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    IVaultBootstrapService vault)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.IsHttps)
            return AuthenticateResult.Fail("ConfigVault requires HTTPS.");

        var authorization = Request.Headers.Authorization.ToString();
        if (!authorization.StartsWith("Bearer cv1.", StringComparison.Ordinal))
            return AuthenticateResult.NoResult();

        var credential = await vault.AuthenticateAsync(authorization[7..], Context.RequestAborted).ConfigureAwait(false);
        if (credential is null)
        {
            // Never log the token or its hash.
            AuthenticationDenied(Logger);
            return AuthenticateResult.Fail("Invalid or inactive ConfigVault credential.");
        }

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, credential.Id.Value.ToString()),
            new Claim(ClaimTypes.Name, credential.Service),
        ], VaultPermissions.ReaderScheme);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), VaultPermissions.ReaderScheme));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return base.HandleChallengeAsync(properties);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "ConfigVault reader authentication denied.")]
    private static partial void AuthenticationDenied(ILogger logger);
}
