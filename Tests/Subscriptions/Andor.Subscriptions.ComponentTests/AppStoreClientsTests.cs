using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Andor.Subscriptions.Application.Billing;
using Andor.Subscriptions.Domain.Subscriptions;
using Andor.Subscriptions.Infrastructure.Billing;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>The App Store and Google Play clients against canned store answers: requests sent and states read.</summary>
public sealed class AppStoreClientsTests : IDisposable
{
    private const string User = "bbbbbbbb-0000-0000-0000-000000000002";
    private const string Audience = "https://api.test/webhooks/google";
    private const string PushAccount = "push@lemven.iam.gserviceaccount.com";

    private readonly ECDsa _appleKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly RSA _googleKey = RSA.Create(2048);
    private readonly Answers _answers = new();
    private readonly DateTimeOffset _expires = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _appleKey.Dispose();
        _googleKey.Dispose();
        _answers.Dispose();
    }

    [Fact]
    public async Task Apple_ReadsTheSubscription_WithASignedRequest()
    {
        _answers.Add("https://api.storekit.apple.com/", AppleStatuses(1));

        var byId = await Apple().GetSubscriptionAsync("1000", Token);
        var bySignedTransaction = await Apple().GetSubscriptionAsync(Jws(new { transactionId = "1001", originalTransactionId = "1000" }), Token);

        Assert.Equal(new StoreSubscription("1000", "lemven_pro_monthly", SubscriptionStatus.Active, _expires.UtcDateTime, true, Guid.Parse(User)), byId);
        Assert.Equal(byId, bySignedTransaction);
        Assert.All(_answers.Requests, r => Assert.EndsWith("/inApps/v1/subscriptions/1000", r.Url, StringComparison.Ordinal));
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(_answers.Requests[0].Token, new TokenValidationParameters
        {
            ValidIssuer = "issuer",
            ValidAudience = "appstoreconnect-v1",
            IssuerSigningKey = new ECDsaSecurityKey(_appleKey),
        });
        Assert.True(result.IsValid, result.Exception?.Message);
        Assert.Equal("com.lareo.lareoApp", result.Claims["bid"]);
    }

    [Theory]
    [InlineData(2, SubscriptionStatus.Expired)]
    [InlineData(3, SubscriptionStatus.Expired)]
    [InlineData(4, SubscriptionStatus.PastDue)]
    [InlineData(5, SubscriptionStatus.Canceled)]
    public async Task Apple_Statuses(int status, SubscriptionStatus expected)
    {
        _answers.Add("https://api.storekit.apple.com/", AppleStatuses(status));

        var subscription = await Apple().GetSubscriptionAsync("1000", Token);

        Assert.Equal(expected, subscription!.Status);
        Assert.Equal(status == 4 ? _expires.AddDays(16).UtcDateTime : _expires.UtcDateTime, subscription.CurrentPeriodEnd);
    }

    [Fact]
    public async Task Apple_AFreeTrial_IsTrialing()
    {
        _answers.Add("https://api.storekit.apple.com/", AppleStatuses(1, trial: true));

        var subscription = await Apple().GetSubscriptionAsync("1000", Token);

        Assert.Equal((SubscriptionStatus.Trialing, _expires.UtcDateTime), (subscription!.Status, subscription.TrialEnd));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task Apple_LooksInTheSandbox_ForAppReviewPurchases(HttpStatusCode production)
    {
        _answers.Add("https://api.storekit.apple.com/", "{}", production);
        _answers.Add("https://api.storekit-sandbox.apple.com/", AppleStatuses(1));

        Assert.NotNull(await Apple().GetSubscriptionAsync("1000", Token));
    }

    [Fact]
    public async Task Apple_UnknownIsNull_ButARefusedKeyOrAnOutageIsAnError()
    {
        _answers.Add("https://api.storekit-sandbox.apple.com/", "{}", HttpStatusCode.NotFound);
        _answers.Add("https://api.storekit.apple.com/", "{}", HttpStatusCode.NotFound);
        Assert.Null(await Apple().GetSubscriptionAsync("1000", Token));
        Assert.Null(await Apple().GetSubscriptionAsync("../1000", Token));

        _answers.Add("https://api.storekit.apple.com/", "{}", HttpStatusCode.Unauthorized);
        await Assert.ThrowsAsync<HttpRequestException>(() => Apple().GetSubscriptionAsync("1000", Token));
        _answers.Add("https://api.storekit.apple.com/", "{}", HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<HttpRequestException>(() => Apple().GetSubscriptionAsync("1000", Token));

        _answers.Add("https://api.storekit.apple.com/", AppleStatuses(1, bundleId: "com.other"));
        Assert.Null(await Apple().GetSubscriptionAsync("1000", Token));
    }

    [Fact]
    public async Task Apple_Notifications()
    {
        string Payload(string bundleId) => JsonSerializer.Serialize(new
        {
            signedPayload = Jws(new
            {
                notificationUUID = "uuid",
                notificationType = "DID_CHANGE_RENEWAL_STATUS",
                subtype = "AUTO_RENEW_DISABLED",
                data = new { bundleId, signedTransactionInfo = Jws(new { originalTransactionId = "1000" }) },
            }),
        });

        var notification = await Apple().ParseNotificationAsync(Payload("com.lareo.lareoApp"), null, Token);

        Assert.Equal(new StoreNotification("uuid", "DID_CHANGE_RENEWAL_STATUS.AUTO_RENEW_DISABLED", "1000", false), notification);
        foreach (var bad in new[] { "text", "[]", "{}", """{"signedPayload":"a.b.c"}""", """{"signedPayload":1}""", Payload("com.other") })
        {
            await Assert.ThrowsAsync<InvalidWebhookException>(() => Apple().ParseNotificationAsync(bad, null, Token));
        }
    }

    [Fact]
    public async Task Google_ReadsAndAcknowledges_WithOneAccessToken()
    {
        _answers.Add("https://oauth2.googleapis.com/token", """{"access_token":"access","expires_in":3600}""");
        _answers.Add("https://androidpublisher.googleapis.com/", GooglePurchase("ACTIVE"));
        var store = Google();

        var subscription = await store.GetSubscriptionAsync("to/ken", Token);
        await store.AcknowledgeAsync(subscription!, Token);

        Assert.Equal(new StoreSubscription("to/ken", "lemven_pro:monthly", SubscriptionStatus.Active, _expires.UtcDateTime, false,
            Guid.Parse(User), null, "old", true), subscription);
        const string Purchases = "https://androidpublisher.googleapis.com/androidpublisher/v3/applications/com.lareo.lareo_app/purchases";
        Assert.Equal(
            ["https://oauth2.googleapis.com/token", $"{Purchases}/subscriptionsv2/tokens/to%2Fken", $"{Purchases}/subscriptions/lemven_pro/tokens/to%2Fken:acknowledge"],
            _answers.Requests.Select(r => r.Url));
        Assert.Equal("access", _answers.Requests[2].Token);
    }

    [Theory]
    [InlineData("IN_GRACE_PERIOD", 30, SubscriptionStatus.PastDue)]
    [InlineData("CANCELED", 30, SubscriptionStatus.Active)]
    [InlineData("CANCELED", -1, SubscriptionStatus.Expired)]
    [InlineData("ON_HOLD", -1, SubscriptionStatus.Expired)]
    [InlineData("PAUSED", 30, SubscriptionStatus.Expired)]
    [InlineData("PENDING", 30, SubscriptionStatus.Incomplete)]
    public async Task Google_States(string state, int days, SubscriptionStatus expected)
    {
        _answers.Add("https://oauth2.googleapis.com/token", """{"access_token":"access","expires_in":3600}""");
        _answers.Add("https://androidpublisher.googleapis.com/", GooglePurchase(state, DateTimeOffset.UtcNow.AddDays(days)));

        var subscription = await Google().GetSubscriptionAsync("token", Token);

        Assert.Equal((expected, state == "CANCELED"), (subscription!.Status, subscription.CancelAtPeriodEnd));
    }

    [Fact]
    public async Task Google_UnknownIsNull_ButAnOutageIsAnError()
    {
        _answers.Add("https://oauth2.googleapis.com/token", """{"access_token":"access","expires_in":3600}""");
        _answers.Add("https://androidpublisher.googleapis.com/", "{}", HttpStatusCode.Gone);
        Assert.Null(await Google().GetSubscriptionAsync("token", Token));
        Assert.Null(await Google().GetSubscriptionAsync(new string('x', 513), Token));

        _answers.Add("https://androidpublisher.googleapis.com/", "{}", HttpStatusCode.Forbidden);
        await Assert.ThrowsAsync<HttpRequestException>(() => Google().GetSubscriptionAsync("token", Token));
    }

    [Fact]
    public async Task Google_Notifications_NeedGooglesTokenForThisSubscription()
    {
        var key = new RsaSecurityKey(_googleKey) { KeyId = "k1" };
        var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(_googleKey.ExportParameters(false)) { KeyId = "k1" });
        _answers.Add("https://www.googleapis.com/", JsonSerializer.Serialize(new { keys = new[] { new { kty = "RSA", kid = "k1", use = "sig", alg = "RS256", n = jwk.N, e = jwk.E } } }));
        var payload = Push(new { packageName = "com.lareo.lareo_app", subscriptionNotification = new { notificationType = 4, purchaseToken = "token" } });

        var notification = await Google().ParseNotificationAsync(payload, Bearer(key), Token);
        var refund = await Google().ParseNotificationAsync(
            Push(new { packageName = "com.lareo.lareo_app", voidedPurchaseNotification = new { purchaseToken = "token" } }), Bearer(key), Token);

        Assert.Equal(new StoreNotification("m1", "subscription.4", "token", true), notification);
        Assert.Equal("token", refund.Token);
        using var otherRsa = RSA.Create(2048);
        foreach (var authorization in new[]
                 {
                     null, "Bearer x", "Basic x", Bearer(key, audience: "other"), Bearer(key, email: "other@x.com"), Bearer(key, verified: false),
                     Bearer(key, issuer: "https://other"), Bearer(key, minutes: -60), Bearer(new RsaSecurityKey(otherRsa) { KeyId = "k1" }),
                 })
        {
            await Assert.ThrowsAsync<InvalidWebhookException>(() => Google().ParseNotificationAsync(payload, authorization, Token));
        }

        foreach (var bad in new[] { "text", "{}", Push(new { packageName = "com.other" }) })
        {
            await Assert.ThrowsAsync<InvalidWebhookException>(() => Google().ParseNotificationAsync(bad, Bearer(key), Token));
        }
    }

    private AppleAppStore Apple() => new(_answers, Options.Create(new AppleStoreOptions
    {
        BundleId = "com.lareo.lareoApp",
        IssuerId = "issuer",
        KeyId = "key",
        PrivateKey = _appleKey.ExportPkcs8PrivateKeyPem().Replace("\n", "\\n", StringComparison.Ordinal),
    }), TimeProvider.System);

    private GooglePlayStore Google() => new(_answers, Options.Create(new GoogleStoreOptions
    {
        PackageName = "com.lareo.lareo_app",
        ServiceAccount = JsonSerializer.Serialize(new { client_email = "api@x.com", private_key_id = "k", private_key = _googleKey.ExportPkcs8PrivateKeyPem() }),
        PushAudience = Audience,
        PushServiceAccountEmail = PushAccount,
    }), TimeProvider.System);

    private string AppleStatuses(int status, bool trial = false, string bundleId = "com.lareo.lareoApp") => JsonSerializer.Serialize(new
    {
        environment = "Production",
        bundleId,
        data = new[]
        {
            new
            {
                subscriptionGroupIdentifier = "g",
                lastTransactions = new[]
                {
                    new
                    {
                        originalTransactionId = "1000",
                        status,
                        signedTransactionInfo = Jws(new
                        {
                            originalTransactionId = "1000",
                            productId = "lemven_pro_monthly",
                            expiresDate = _expires.ToUnixTimeMilliseconds(),
                            appAccountToken = User,
                            offerDiscountType = trial ? "FREE_TRIAL" : null,
                        }),
                        signedRenewalInfo = Jws(new { autoRenewStatus = 0, gracePeriodExpiresDate = _expires.AddDays(16).ToUnixTimeMilliseconds() }),
                    },
                },
            },
        },
    });

    private string GooglePurchase(string state, DateTimeOffset? expires = null) => JsonSerializer.Serialize(new
    {
        subscriptionState = $"SUBSCRIPTION_STATE_{state}",
        linkedPurchaseToken = "old",
        acknowledgementState = "ACKNOWLEDGEMENT_STATE_PENDING",
        externalAccountIdentifiers = new { obfuscatedExternalAccountId = User },
        lineItems = new[] { new { productId = "lemven_pro", expiryTime = (expires ?? _expires).ToString("O"), offerDetails = new { basePlanId = "monthly" } } },
    });

    private static string Jws(object payload)
        => $"e30.{Base64UrlEncoder.Encode(JsonSerializer.SerializeToUtf8Bytes(payload))}.signature";

    private static string Push(object data) => JsonSerializer.Serialize(new
    {
        message = new { messageId = "m1", data = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(data)) },
    });

    private static string Bearer(SecurityKey key, string audience = Audience, string email = PushAccount, bool verified = true,
        string issuer = "https://accounts.google.com", int minutes = 60)
        => "Bearer " + new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = DateTime.UtcNow.AddHours(-2),
            IssuedAt = DateTime.UtcNow.AddHours(-2),
            Expires = DateTime.UtcNow.AddMinutes(minutes),
            Claims = new Dictionary<string, object> { ["email"] = email, ["email_verified"] = verified },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256),
        });

    /// <summary>Answers each request by the longest registered url prefix.</summary>
    private sealed class Answers : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Dictionary<string, (string Body, HttpStatusCode Status)> _byPrefix = [];

        public List<(string Url, string? Token)> Requests { get; } = [];

        public void Add(string prefix, string body, HttpStatusCode status = HttpStatusCode.OK) => _byPrefix[prefix] = (body, status);

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add((url, request.Headers.Authorization?.Parameter));
            var (body, status) = _byPrefix.First(x => url.StartsWith(x.Key, StringComparison.Ordinal)).Value;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
