using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.ConfigVault.Contracts;
using Microsoft.Extensions.Configuration;

namespace Andor.ConfigVault.Client;

/// <summary>
/// Startup integration for services: <c>await builder.Configuration.AddConfigVaultAsync();</c> right after
/// <c>WebApplication.CreateBuilder</c>, before anything reads configuration. Bootstrap settings:
/// <c>ConfigVault:Url</c> (HTTPS root of the vault) and <c>ConfigVault:Token</c> (the service's reader token).
/// Vault values override every earlier provider (appsettings, User Secrets, environment) without touching files.
/// </summary>
public static class ConfigVaultConfigurationExtensions
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Loads the service's secrets. When neither <c>ConfigVault:Url</c> nor <c>ConfigVault:Token</c> is configured the
    /// call does nothing (standalone run with local User Secrets); when only one is configured startup fails.
    /// </summary>
    public static async Task AddConfigVaultAsync(this ConfigurationManager configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var url = configuration["ConfigVault:Url"];
        var token = configuration["ConfigVault:Token"];
        if (string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(token))
            return;

        using var handler = new HttpClientHandler { AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 16 * 1024 * 1024 };
        var values = await LoadAsync(http, url, token, cancellationToken).ConfigureAwait(false);
        ((IConfigurationBuilder)configuration).AddInMemoryCollection(values);
    }

    public static async Task<Dictionary<string, string?>> LoadAsync(HttpClient http, string? url, string? token,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);

        if (!Uri.TryCreate(url, UriKind.Absolute, out var root) || root.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(root.UserInfo) || !string.IsNullOrEmpty(root.Query) || !string.IsNullOrEmpty(root.Fragment)
            || string.IsNullOrWhiteSpace(token) || token.Any(char.IsWhiteSpace) || token.Any(char.IsControl))
            throw new InvalidOperationException("ConfigVault requires an absolute HTTPS ConfigVault:Url and a provisioned ConfigVault:Token.");

        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(root.AbsoluteUri.TrimEnd('/') + "/v1/vault/bootstrap"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"ConfigVault bootstrap failed with HTTP {(int)response.StatusCode}. Check the service token (expired/revoked) and its assigned secrets.");

        Envelope? envelope;
        try
        {
            envelope = await response.Content.ReadFromJsonAsync<Envelope>(Json, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("ConfigVault returned an invalid bootstrap response.");
        }

        if (envelope?.Data?.Values is not { Count: > 0 and <= 100 } values || envelope.Errors is { Count: > 0 })
            throw new InvalidOperationException("ConfigVault returned an empty or invalid bootstrap response.");

        var snapshot = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in values)
        {
            if (string.IsNullOrWhiteSpace(key) || key.Length > 256 || key.Equals("ConfigVault", StringComparison.OrdinalIgnoreCase)
                || key.StartsWith("ConfigVault:", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(value) || !snapshot.TryAdd(key, value))
                throw new InvalidOperationException("ConfigVault returned an invalid configuration assignment.");
        }

        return snapshot;
    }

    /// <summary>Wire shape of <c>DefaultResponse&lt;VaultBootstrapResponse&gt;</c>; errors are only counted.</summary>
    private sealed record Envelope(VaultBootstrapResponse? Data, List<JsonElement>? Errors);
}
