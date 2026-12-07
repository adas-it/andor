using System.Net.Http.Headers;
using Andor.Accounts.Application;

namespace Andor.Accounts.Service;

/// <summary><c>POST api/account/deactivate</c> on the identity provider that issued the caller's token.</summary>
public sealed class IdentityDeactivation(HttpClient http, ILogger<IdentityDeactivation> logger) : IIdentityDeactivation
{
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
