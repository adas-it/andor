using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Identity.Application;

namespace Andor.Identity.Tests;

/// <summary>Two-step verification managed by the person with their token: the endpoints the app's screens call.</summary>
public sealed class OwnTwoStepTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string Path = "/api/account/two-step";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;

    private async Task<HttpClient> SignedInAsync(string userName)
    {
        await factory.CreateUserAsync(userName);
        var client = factory.CreateBrowser();
        var token = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["username"] = userName,
            ["password"] = AccountFixture.StrongPassword,
            ["client_id"] = "kenobi",
        }), Ct);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", (await JsonAsync(token)).GetProperty("access_token").GetString());
        return client;
    }

    private string CodeOf(string secret) => TotpMfaService.ComputeCode(secret, factory.Clock.Now);

    [Fact]
    public async Task Is_turned_on_with_a_code_of_the_new_key_and_off_with_another()
    {
        var client = await SignedInAsync("own-two-step");
        var before = await JsonAsync(await client.GetAsync(Path, Ct));

        var enrollment = await JsonAsync(await client.PostAsync($"{Path}/enrollment", null, Ct));
        var secret = enrollment.GetProperty("secret").GetString()!;
        var wrong = await client.PostAsJsonAsync($"{Path}/confirm", new { code = "000000" }, Ct);
        var failures = (await factory.ReloadUserAsync("own-two-step")).AccessFailedCount;
        var confirmed = await JsonAsync(await client.PostAsJsonAsync($"{Path}/confirm", new { code = CodeOf(secret) }, Ct));
        var on = await JsonAsync(await client.GetAsync(Path, Ct));
        factory.Clock.Advance(TimeSpan.FromSeconds(60));
        var refused = await client.PostAsJsonAsync($"{Path}/disable", new { code = "000000" }, Ct);
        var off = await client.PostAsJsonAsync($"{Path}/disable", new { code = CodeOf(secret) }, Ct);

        before.GetProperty("enabled").GetBoolean().Should().BeFalse();
        before.GetProperty("canDisable").GetBoolean().Should().BeTrue();
        enrollment.GetProperty("provisioningUri").GetString().Should().StartWith("otpauth://totp/Lemven");
        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        failures.Should().Be(1);
        confirmed.GetProperty("recoveryCodes").GetArrayLength().Should().Be(10);
        on.GetProperty("enabled").GetBoolean().Should().BeTrue();
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        off.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await factory.ReloadUserAsync("own-two-step")).MfaEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Refuses_what_does_not_fit_the_current_state_and_anonymous_callers()
    {
        var client = await SignedInAsync("own-two-step-state");

        var confirmWithoutKey = await client.PostAsJsonAsync($"{Path}/confirm", new { code = "000000" }, Ct);
        var disableWhenOff = await client.PostAsJsonAsync($"{Path}/disable", new { code = "000000" }, Ct);
        var anonymous = await factory.CreateBrowser().GetAsync(Path, Ct);

        confirmWithoutKey.StatusCode.Should().Be(HttpStatusCode.Conflict);
        disableWhenOff.StatusCode.Should().Be(HttpStatusCode.Conflict);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
