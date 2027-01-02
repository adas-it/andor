using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Domain.Subscriptions;
using Microsoft.Extensions.Options;

namespace Andor.Subscriptions.Infrastructure.Billing;

/// <summary>
/// <c>Stores:Apple</c> configuration. <see cref="PrivateKey"/> (the .p8 file of an In-App Purchase key) comes from
/// ConfigVault (<c>apple-iap-private-key</c>); the ids are not secret.
/// </summary>
public sealed class AppleStoreOptions
{
    public const string SectionName = "Stores:Apple";

    public string? BundleId { get; set; }

    public string? IssuerId { get; set; }

    public string? KeyId { get; set; }

    public string? PrivateKey { get; set; }

    public string ProductionUrl { get; set; } = "https://api.storekit.apple.com";

    public string SandboxUrl { get; set; } = "https://api.storekit-sandbox.apple.com";
}

/// <summary>
/// App Store through the App Store Server API. Nothing the phone or a notification says is trusted: both only give a
/// transaction id, and the subscription is read from Apple over TLS with our key.
/// </summary>
public sealed class AppleAppStore(IHttpClientFactory clients, IOptions<AppleStoreOptions> options, TimeProvider clock) : IAppStore
{
    public const string HttpClientName = "apple-app-store";

    private readonly AppleStoreOptions _options = options.Value;

    public BillingProvider Provider => BillingProvider.Apple;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.BundleId) && !string.IsNullOrWhiteSpace(_options.IssuerId)
                                && !string.IsNullOrWhiteSpace(_options.KeyId) && !string.IsNullOrWhiteSpace(_options.PrivateKey);

    public async Task<StoreSubscription?> GetSubscriptionAsync(string token, CancellationToken cancellationToken)
    {
        var signed = StoreJwt.ReadPayload(token);
        var transactionId = signed is null ? token : Text(signed, "originalTransactionId") ?? Text(signed, "transactionId");
        if (transactionId is not { Length: > 0 and <= 64 } || !transactionId.All(char.IsAsciiDigit))
        {
            return null;
        }

        var statuses = await ReadStatusesAsync(transactionId, cancellationToken);
        if (statuses is null || Text(statuses, "bundleId") != _options.BundleId)
        {
            return null;
        }

        // One subscription group is sold, and a group has at most one running subscription per Apple account.
        var subscriptions = (statuses["data"] as JsonArray ?? [])
            .SelectMany(group => group?["lastTransactions"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(ToSubscription)
            .OfType<StoreSubscription>()
            .ToList();
        return subscriptions.Find(s => s.SubscriptionId == transactionId)
               ?? subscriptions.OrderByDescending(s => s.CurrentPeriodEnd).FirstOrDefault();
    }

    /// <summary>The app finishes the transaction itself, after this API accepted it.</summary>
    public Task AcknowledgeAsync(StoreSubscription subscription, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<StoreNotification> ParseNotificationAsync(string payload, string? authorization, CancellationToken cancellationToken)
    {
        JsonObject? notification;
        try
        {
            notification = StoreJwt.ReadPayload((JsonNode.Parse(payload) as JsonObject)?["signedPayload"]?.GetValue<string>());
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidWebhookException("Not an App Store notification.", ex);
        }

        var id = Text(notification, "notificationUUID") ?? throw new InvalidWebhookException("Not an App Store notification.");
        var data = notification!["data"] as JsonObject;
        if (data is not null && Text(data, "bundleId") != _options.BundleId)
        {
            throw new InvalidWebhookException("Notification of another app.");
        }

        var transaction = StoreJwt.ReadPayload(Text(data, "signedTransactionInfo"));
        var type = string.Join('.', new[] { Text(notification, "notificationType"), Text(notification, "subtype") }.Where(x => x is not null));
        return Task.FromResult(new StoreNotification(id, type, Text(transaction, "originalTransactionId"), IsAuthenticated: false));
    }

    /// <summary>
    /// Production first, then the sandbox, as Apple asks: App Review and TestFlight buy in the sandbox with the production
    /// app. Production also answers 401 while the app was never released.
    /// </summary>
    private async Task<JsonObject?> ReadStatusesAsync(string transactionId, CancellationToken cancellationToken)
    {
        using var production = await SendAsync(_options.ProductionUrl, transactionId, cancellationToken);
        if (production.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Unauthorized))
        {
            return await ReadAsync(production, cancellationToken);
        }

        using var sandbox = await SendAsync(_options.SandboxUrl, transactionId, cancellationToken);
        if (sandbox.StatusCode == HttpStatusCode.NotFound)
        {
            return production.StatusCode == HttpStatusCode.NotFound
                ? null
                : throw new HttpRequestException("The App Store refused the API key.", null, production.StatusCode);
        }

        return await ReadAsync(sandbox, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAsync(string baseUrl, string transactionId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var jwt = StoreJwt.SignEs256(_options.PrivateKey!, _options.KeyId!, new
        {
            iss = _options.IssuerId,
            iat = now.ToUnixTimeSeconds(),
            exp = now.AddMinutes(10).ToUnixTimeSeconds(),
            aud = "appstoreconnect-v1",
            bid = _options.BundleId,
        });

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl.TrimEnd('/')}/inApps/v1/subscriptions/{transactionId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        return await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
    }

    private static async Task<JsonObject?> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
    }

    private static StoreSubscription? ToSubscription(JsonObject item)
    {
        var transaction = StoreJwt.ReadPayload(Text(item, "signedTransactionInfo"));
        var renewal = StoreJwt.ReadPayload(Text(item, "signedRenewalInfo"));
        var id = Text(item, "originalTransactionId") ?? Text(transaction, "originalTransactionId");
        var productId = Text(transaction, "productId");
        if (id is null || productId is null)
        {
            return null;
        }

        var expires = Date(transaction, "expiresDate");
        var isTrial = Text(transaction, "offerDiscountType") == "FREE_TRIAL";

        // 1 active, 2 expired, 3 billing retry (no access), 4 grace period (access while Apple retries), 5 revoked.
        var status = Text(item, "status") switch
        {
            "1" => isTrial ? SubscriptionStatus.Trialing : SubscriptionStatus.Active,
            "4" => SubscriptionStatus.PastDue,
            "5" => SubscriptionStatus.Canceled,
            _ => SubscriptionStatus.Expired,
        };

        return new StoreSubscription(id, productId, status,
            status == SubscriptionStatus.PastDue ? Date(renewal, "gracePeriodExpiresDate") ?? expires : expires,
            Text(renewal, "autoRenewStatus") == "0",
            Guid.TryParse(Text(transaction, "appAccountToken"), out var user) ? user : null,
            isTrial ? expires : null);
    }

    private static string? Text(JsonObject? json, string name) => json?[name] is JsonValue value ? value.ToString() : null;

    private static DateTime? Date(JsonObject? json, string name)
        => long.TryParse(Text(json, name), out var milliseconds) ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime : null;
}
