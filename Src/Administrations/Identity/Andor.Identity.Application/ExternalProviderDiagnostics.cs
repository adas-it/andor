namespace Andor.Identity.Application;

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

public sealed record ExternalProviderConnectionTest(bool Success, string? FailureCode, int? HttpStatusCode, long ElapsedMilliseconds);

public sealed record ExternalMappingTraceStep(string ExternalGroup, string AndorGroup, int Priority, bool Matched);

public sealed record ExternalMappingPreview(
    bool Granted,
    string? PrimaryGroup,
    IReadOnlyList<string> Groups,
    IReadOnlyList<ExternalMappingTraceStep> Trace);

/// <summary>
/// Checks that an authority publishes usable OpenID Connect discovery metadata: it answers over HTTPS, its issuer
/// matches the configured authority and the endpoints are HTTPS. The download refuses link-local and unspecified
/// addresses after DNS resolution, does not follow redirects and is limited in time and size. Nothing is stored.
/// </summary>
public sealed class ExternalProviderDiagnostics(IHttpClientFactory httpClients)
{
    public const string HttpClientName = "ExternalProviderDiagnostics";
    public const string InvalidAuthority = "invalid_authority";
    public const string MetadataUnavailable = "metadata_unavailable";
    public const string InvalidMetadata = "invalid_metadata";
    public const string IssuerMismatch = "issuer_mismatch";

    private const int MaximumMetadataBytes = 256 * 1024;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public async Task<ExternalProviderConnectionTest> TestConnectionAsync(string? authority, CancellationToken cancellationToken)
    {
        var configured = (authority ?? "").Trim();
        if (!ExternalProviders.IsValidAuthority(configured))
            return new(false, InvalidAuthority, null, 0);

        var expectedIssuer = configured.TrimEnd('/');
        var address = new Uri($"{expectedIssuer}/.well-known/openid-configuration", UriKind.Absolute);
        var timer = Stopwatch.StartNew();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Timeout);
            using var response = await httpClients.CreateClient(HttpClientName)
                .GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return new(false, MetadataUnavailable, (int)response.StatusCode, timer.ElapsedMilliseconds);

            await response.Content.LoadIntoBufferAsync(MaximumMetadataBytes, timeout.Token);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            var status = (int)response.StatusCode;
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !IsHttps(root, "authorization_endpoint") || !IsHttps(root, "token_endpoint") || !IsHttps(root, "jwks_uri"))
                return new(false, InvalidMetadata, status, timer.ElapsedMilliseconds);

            var issuer = root.TryGetProperty("issuer", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            return string.Equals(issuer?.TrimEnd('/'), expectedIssuer, StringComparison.Ordinal)
                ? new(true, null, status, timer.ElapsedMilliseconds)
                : new(false, IssuerMismatch, status, timer.ElapsedMilliseconds);
        }
        catch (JsonException)
        {
            return new(false, InvalidMetadata, null, timer.ElapsedMilliseconds);
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or IOException
                                          && !cancellationToken.IsCancellationRequested)
        {
            return new(false, MetadataUnavailable, null, timer.ElapsedMilliseconds);
        }
    }

    internal static IServiceCollection AddExternalProviderDiagnostics(IServiceCollection services)
    {
        _ = services.AddHttpClient(HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                ConnectCallback = ConnectAsync,
            });
        _ = services.AddTransient<ExternalProviderDiagnostics>();
        return services;
    }

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = (await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken))
            .Where(address => !ExternalProviders.IsUnsafeAddress(address))
            .ToArray();
        if (addresses.Length == 0)
            throw new HttpRequestException("The target address is not allowed.");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool IsHttps(JsonElement root, string name)
        => root.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String
            && Uri.TryCreate(value.GetString(), UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps;
}
