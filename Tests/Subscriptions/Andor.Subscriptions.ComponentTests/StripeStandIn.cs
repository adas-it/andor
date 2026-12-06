using System.Net;
using System.Reflection;
using System.Text;
using Andor.Subscriptions.Infrastructure.Billing;
using Stripe;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>One request captured by <see cref="StripeStandIn"/>.</summary>
internal sealed record StripeRequest(string Method, string Path, string? Authorization, IReadOnlyDictionary<string, string> Form)
{
    public static IReadOnlyDictionary<string, string> ParseForm(string encoded)
    {
        var form = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in encoded.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            form[Decode(parts[0])] = parts.Length > 1 ? Decode(parts[1]) : string.Empty;
        }

        return form;
    }

    private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));
}

/// <summary>
/// Stripe stand-in: a fake <see cref="HttpMessageHandler"/> behind the SDK's own <see cref="SystemNetHttpClient"/>, answering
/// canned JSON keyed by "METHOD /path". Nothing leaves the process. The provider builds its Stripe client lazily from the
/// API key and offers no injection point, so <see cref="Install"/> places the client in its private field.
/// </summary>
internal sealed class StripeStandIn : HttpMessageHandler
{
    private const string ClientField = "_client";

    private readonly Dictionary<string, string> _responses = new(StringComparer.Ordinal);

    public List<StripeRequest> Requests { get; } = [];

    public StripeStandIn Respond(string method, string path, string json)
    {
        _responses[$"{method} {path}"] = json;
        return this;
    }

    /// <summary>Makes <paramref name="provider"/> talk to this stand-in instead of api.stripe.com.</summary>
    public StripeStandIn Install(StripePaymentProvider provider, string apiKey)
    {
        var field = typeof(StripePaymentProvider).GetField(ClientField, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{nameof(StripePaymentProvider)} no longer keeps its client in '{ClientField}'.");
        var http = new SystemNetHttpClient(new HttpClient(this), maxNetworkRetries: 0);
        field.SetValue(provider, new StripeClient(apiKey, httpClient: http));
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        Requests.Add(new StripeRequest(request.Method.Method, path, request.Headers.Authorization?.ToString(), StripeRequest.ParseForm(body)));

        if (_responses.TryGetValue($"{request.Method.Method} {path}", out var json))
        {
            return Json(HttpStatusCode.OK, json);
        }

        return Json(HttpStatusCode.NotFound,
            """{"error":{"type":"invalid_request_error","code":"resource_missing","message":"No such object."}}""");
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json)
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
