using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Domain.Subscriptions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Andor.Subscriptions.Infrastructure.Billing;

/// <summary>
/// <c>Stores:Google</c> configuration. <see cref="ServiceAccount"/> (the JSON key of a service account with access to the
/// app in the Play Console) comes from ConfigVault (<c>google-play-service-account</c>). The two push values are the
/// audience and the service account chosen on the Pub/Sub push subscription that delivers the notifications.
/// </summary>
public sealed class GoogleStoreOptions
{
    public const string SectionName = "Stores:Google";

    public string? PackageName { get; set; }

    public string? ServiceAccount { get; set; }

    public string? PushAudience { get; set; }

    public string? PushServiceAccountEmail { get; set; }

    public string ApiUrl { get; set; } = "https://androidpublisher.googleapis.com";

    public string TokenUrl { get; set; } = "https://oauth2.googleapis.com/token";

    public string CertificatesUrl { get; set; } = "https://www.googleapis.com/oauth2/v3/certs";
}

/// <summary>Google Play through the Android Publisher API (<c>purchases.subscriptionsv2</c>).</summary>
public sealed class GooglePlayStore(IHttpClientFactory clients, IOptions<GoogleStoreOptions> options, TimeProvider clock) : IAppStore
{
    public const string HttpClientName = "google-play-store";

    private static readonly string[] GoogleIssuers = ["https://accounts.google.com", "accounts.google.com"];
    private static readonly TimeSpan CertificatesLifetime = TimeSpan.FromHours(1);

    private readonly GoogleStoreOptions _options = options.Value;
    private (string Value, DateTimeOffset Until)? _accessToken;
    private (IList<SecurityKey> Keys, DateTimeOffset Until)? _certificates;

    public BillingProvider Provider => BillingProvider.Google;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_options.PackageName) && !string.IsNullOrWhiteSpace(_options.ServiceAccount);

    public async Task<StoreSubscription?> GetSubscriptionAsync(string token, CancellationToken cancellationToken)
    {
        if (token.Length > Subscription.ProviderSubscriptionIdMaxLength)
        {
            return null;
        }

        using var response = await SendAsync(HttpMethod.Get, $"subscriptionsv2/tokens/{Uri.EscapeDataString(token)}", null, cancellationToken);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.Gone)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var purchase = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
        return purchase is null ? null : ToSubscription(token, purchase);
    }

    public async Task AcknowledgeAsync(StoreSubscription subscription, CancellationToken cancellationToken)
    {
        var product = Uri.EscapeDataString(subscription.ProductId.Split(':')[0]);
        using var response = await SendAsync(HttpMethod.Post,
            $"subscriptions/{product}/tokens/{Uri.EscapeDataString(subscription.SubscriptionId)}:acknowledge",
            JsonContent.Create(new { }), cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task<StoreNotification> ParseNotificationAsync(string payload, string? authorization, CancellationToken cancellationToken)
    {
        await CheckSenderAsync(authorization, cancellationToken);
        try
        {
            var message = JsonNode.Parse(payload)?["message"];
            if (message?["messageId"]?.GetValue<string>() is not { } id || message["data"]?.GetValue<string>() is not { } encoded)
            {
                throw new InvalidWebhookException("Not a Pub/Sub message.");
            }

            var data = JsonNode.Parse(Convert.FromBase64String(encoded));
            if (data is null || data["packageName"]?.GetValue<string>() != _options.PackageName)
            {
                throw new InvalidWebhookException("Notification of another app.");
            }

            // A refund (voided purchase) comes apart from the subscription notifications, with the same token.
            var subscription = data["subscriptionNotification"];
            return new StoreNotification(id,
                subscription is null ? "other" : $"subscription.{subscription["notificationType"]}",
                (subscription ?? data["voidedPurchaseNotification"])?["purchaseToken"]?.GetValue<string>(),
                IsAuthenticated: true);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            throw new InvalidWebhookException("Not a Google Play notification.", ex);
        }
    }

    /// <summary>Pub/Sub signs each push with a Google token for our audience and service account.</summary>
    private async Task CheckSenderAsync(string? authorization, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.PushAudience) || string.IsNullOrWhiteSpace(_options.PushServiceAccountEmail))
        {
            throw new InvalidWebhookException("Stores:Google:PushAudience and PushServiceAccountEmail are not set.");
        }

        if (!AuthenticationHeaderValue.TryParse(authorization, out var header) || header is not { Scheme: "Bearer", Parameter: { } jwt })
        {
            throw new InvalidWebhookException("The push has no token.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(jwt, new TokenValidationParameters
        {
            ValidIssuers = GoogleIssuers,
            ValidAudience = _options.PushAudience,
            IssuerSigningKeys = await GetCertificatesAsync(cancellationToken),
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            RequireExpirationTime = true,
            LifetimeValidator = (notBefore, expires, _, _) => expires > now.AddMinutes(-5) && (notBefore is null || notBefore < now.AddMinutes(5)),
        });
        if (!result.IsValid)
        {
            throw new InvalidWebhookException("The push token is not valid.", result.Exception);
        }

        var verified = result.Claims.TryGetValue("email_verified", out var flag)
                       && string.Equals(flag?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        if (!verified || !result.Claims.TryGetValue("email", out var email) || email as string != _options.PushServiceAccountEmail)
        {
            throw new InvalidWebhookException("The push comes from another account.");
        }
    }

    private async Task<IList<SecurityKey>> GetCertificatesAsync(CancellationToken cancellationToken)
    {
        if (_certificates is { } cached && cached.Until > clock.GetUtcNow())
        {
            return cached.Keys;
        }

        var json = await clients.CreateClient(HttpClientName).GetStringAsync(_options.CertificatesUrl, cancellationToken);
        var keys = new JsonWebKeySet(json).GetSigningKeys();
        _certificates = (keys, clock.GetUtcNow() + CertificatesLifetime);
        return keys;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method,
            $"{_options.ApiUrl.TrimEnd('/')}/androidpublisher/v3/applications/{_options.PackageName}/purchases/{path}");
        request.Content = content;
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(cancellationToken));
        return await clients.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (_accessToken is { } cached && cached.Until > now)
        {
            return cached.Value;
        }

        var account = JsonNode.Parse(_options.ServiceAccount!)!;
        var assertion = StoreJwt.SignRs256(account["private_key"]!.GetValue<string>(), account["private_key_id"]?.GetValue<string>(), new
        {
            iss = account["client_email"]!.GetValue<string>(),
            scope = "https://www.googleapis.com/auth/androidpublisher",
            aud = _options.TokenUrl,
            iat = now.ToUnixTimeSeconds(),
            exp = now.AddMinutes(30).ToUnixTimeSeconds(),
        });

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
            ["assertion"] = assertion,
        });
        using var response = await clients.CreateClient(HttpClientName).PostAsync(_options.TokenUrl, form, cancellationToken);
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken))!;
        var value = token["access_token"]!.GetValue<string>();
        _accessToken = (value, now.AddSeconds((token["expires_in"]?.GetValue<int>() ?? 3600) - 60));
        return value;
    }

    private StoreSubscription? ToSubscription(string token, JsonObject purchase)
    {
        var item = (purchase["lineItems"] as JsonArray ?? []).OfType<JsonObject>()
            .OrderByDescending(x => Date(x["expiryTime"])).FirstOrDefault();
        if (item?["productId"]?.GetValue<string>() is not { } productId)
        {
            return null;
        }

        var basePlan = item["offerDetails"]?["basePlanId"]?.GetValue<string>();
        var expires = Date(item["expiryTime"]);
        var isTrial = item["offerPhase"]?["freeTrial"] is not null;
        var state = purchase["subscriptionState"]?.GetValue<string>();

        // On hold and paused subscriptions give no access until Google recovers them. Canceled ones run to the expiry.
        var status = state switch
        {
            "SUBSCRIPTION_STATE_ACTIVE" => isTrial ? SubscriptionStatus.Trialing : SubscriptionStatus.Active,
            "SUBSCRIPTION_STATE_IN_GRACE_PERIOD" => SubscriptionStatus.PastDue,
            "SUBSCRIPTION_STATE_CANCELED" when expires > clock.GetUtcNow().UtcDateTime
                => isTrial ? SubscriptionStatus.Trialing : SubscriptionStatus.Active,
            "SUBSCRIPTION_STATE_PENDING" => SubscriptionStatus.Incomplete,
            _ => SubscriptionStatus.Expired,
        };

        return new StoreSubscription(token, basePlan is null ? productId : $"{productId}:{basePlan}", status, expires,
            state == "SUBSCRIPTION_STATE_CANCELED",
            Guid.TryParse(purchase["externalAccountIdentifiers"]?["obfuscatedExternalAccountId"]?.GetValue<string>(), out var user) ? user : null,
            isTrial ? expires : null,
            purchase["linkedPurchaseToken"]?.GetValue<string>(),
            purchase["acknowledgementState"]?.GetValue<string>() == "ACKNOWLEDGEMENT_STATE_PENDING");
    }

    private static DateTime? Date(JsonNode? value)
        => DateTimeOffset.TryParse(value?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? date.UtcDateTime
            : null;
}
