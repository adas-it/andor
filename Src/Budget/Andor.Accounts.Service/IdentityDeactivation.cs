using System.Net.Http.Headers;
using Andor.Accounts.Application;

namespace Andor.Accounts.Service;

/// <summary><c>POST api/account/deactivate</c> on the identity provider that issued the caller's token.</summary>
public sealed class IdentityDeactivation(HttpClient http, ILogger<IdentityDeactivation> logger) : IIdentityDeactivation
{
    /// <summary>The authority with a trailing slash, so a path such as /identity is kept by relative requests.</summary>
    public static Uri? BaseAddress(string? authority)
        => Uri.TryCreate(authority, UriKind.Absolute, out var uri)
            ? new UriBuilder(uri) { Path = $"{uri.AbsolutePath.TrimEnd('/')}{Uri.SchemeDelimiter[1]}" }.Uri
            : null;

    public async Task<bool> DeactivateAsync(string bearerToken, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "api/account/deactivate");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Identity answered {Status} to a deactivation.", (int)response.StatusCode);
            }

            return response.IsSuccessStatusCode;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not reach Identity to deactivate a user.");
            return false;
        }
    }
}
