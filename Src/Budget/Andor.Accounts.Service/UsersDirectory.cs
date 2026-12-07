using System.Net.Http.Headers;
using System.Text.Json;

namespace Andor.Accounts.Service;

/// <summary>
/// Reads the caller's own name from the Users module (<c>GET v1/users/{id}</c>, with the caller's token). Used to
/// fill member profiles that never got a <c>UserCreatedDomainEvent</c>.
/// </summary>
public sealed class UsersDirectory(HttpClient http, ILogger<UsersDirectory> logger)
{
    public const string BaseUrlKey = "Users:BaseUrl";
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Sonar", "S1075",
        Justification = "Service discovery name used when the configuration has no URL.")]
    public const string DefaultBaseUrl = "https+http://user-service";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <returns>(first name, last name), or null when Users cannot tell.</returns>
    public async Task<(string? FirstName, string? LastName)?> OwnNameAsync(Guid userId, string bearerToken,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"v1/users/{userId:D}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Users answered {Status} for the name of {UserId}.", (int)response.StatusCode, userId);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var body = await JsonSerializer.DeserializeAsync<Envelope>(stream, Json, cancellationToken);
            return body?.Data is { } user ? (user.FirstName, user.LastName) : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Could not read the name of {UserId} from Users.", userId);
            return null;
        }
    }

    private sealed record Envelope(UserPayload? Data);

    private sealed record UserPayload(string? FirstName, string? LastName);
}
