using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Andor.Identity.Binder;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;

namespace Andor.Identity.Tests;

/// <summary>
/// OpenIddict issuer pinning: when a public URL is configured, token issuance and local validation use it regardless of
/// the Host header a reverse proxy forwards (for example Azure App Service's internal <c>*.azurewebsites.net</c> host).
/// </summary>
public sealed class ServerIssuerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ConfiguredIssuer_prefers_IdentityProvider_Authority_and_falls_back_to_Identity_PublicUrl()
    {
        var both = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IdentityProvider:Authority"] = "https://identity.lemven.com",
            ["Identity:PublicUrl"] = "https://fallback.lemven.com",
        }).Build();

        var placeholderWithFallback = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IdentityProvider:Authority"] = "https://REPLACE",
            ["Identity:PublicUrl"] = "https://identity.lemven.com",
        }).Build();

        var onlyPlaceholder = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IdentityProvider:Authority"] = "https://REPLACE",
        }).Build();

        var insecure = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["IdentityProvider:Authority"] = "http://identity.lemven.com",
        }).Build();

        UseIdentityExtensions.ConfiguredIssuer(both).Should().Be(new Uri("https://identity.lemven.com"));
        UseIdentityExtensions.ConfiguredIssuer(placeholderWithFallback).Should().Be(new Uri("https://identity.lemven.com"));
        UseIdentityExtensions.ConfiguredIssuer(onlyPlaceholder).Should().BeNull();
        UseIdentityExtensions.ConfiguredIssuer(insecure).Should().BeNull();
    }

    [Fact]
    public async Task A_token_issued_under_the_public_issuer_is_accepted_when_called_through_another_host()
    {
        await using var factory = new IdentityApiFactory();
        factory.Settings["IdentityProvider:Authority"] = "https://identity.example.test";

        await factory.CreateUserAsync("issuer-user");

        // Discovery and token issuance run against the public domain.
        var publicClient = factory.CreateBrowser();
        publicClient.DefaultRequestHeaders.Host = "identity.example.test";

        var discovery = await publicClient.GetAsync("/.well-known/openid-configuration", Ct);
        discovery.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var doc = JsonDocument.Parse(await discovery.Content.ReadAsStringAsync(Ct)))
        {
            doc.RootElement.GetProperty("issuer").GetString().Should().Be("https://identity.example.test/");
        }

        var tokenResponse = await publicClient.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = "kenobi",
            ["username"] = "issuer-user",
            ["password"] = AccountFixture.StrongPassword,
            ["scope"] = "openid email profile",
        }), Ct);
        tokenResponse.StatusCode.Should().Be(HttpStatusCode.OK, await tokenResponse.Content.ReadAsStringAsync(Ct));

        string accessToken;
        using (var doc = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(Ct)))
        {
            accessToken = doc.RootElement.GetProperty("access_token").GetString()!;
        }

        using (var claims = JsonDocument.Parse(Base64UrlTextEncoder.Decode(accessToken.Split('.')[1])))
        {
            claims.RootElement.GetProperty("iss").GetString().Should().Be("https://identity.example.test/");
        }

        // Subsequent API call arrives via YARP with the backend's internal host name.
        var proxiedClient = factory.CreateBrowser();
        proxiedClient.DefaultRequestHeaders.Host = "andor-user-identity.azurewebsites.net";
        proxiedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var apiResponse = await proxiedClient.GetAsync("/api/account/two-step", Ct);
        apiResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Identity_PublicUrl_pins_the_issuer_when_Authority_is_left_as_placeholder()
    {
        await using var factory = new IdentityApiFactory();
        factory.Settings["IdentityProvider:Authority"] = "https://REPLACE";
        factory.Settings["Identity:PublicUrl"] = "https://public-identity.example.test";

        var proxiedClient = factory.CreateBrowser();
        proxiedClient.DefaultRequestHeaders.Host = "andor-user-identity.azurewebsites.net";

        var discovery = await proxiedClient.GetAsync("/.well-known/openid-configuration", Ct);
        discovery.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await discovery.Content.ReadAsStringAsync(Ct));
        doc.RootElement.GetProperty("issuer").GetString().Should().Be("https://public-identity.example.test/");
    }
}
