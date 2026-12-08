using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Andor.Identity.Tests;

/// <summary>The person's own password, changed from the app with their token.</summary>
public sealed class OwnPasswordTests(IdentityApiFactory factory) : IClassFixture<IdentityApiFactory>
{
    private const string Path = "/api/account/password";
    private const string NewPassword = "Another-Strong-Passw0rd!";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct)).RootElement;

    private Task<HttpResponseMessage> SignInAsync(string userName, string password)
        => factory.CreateBrowser().PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["username"] = userName,
            ["password"] = password,
            ["client_id"] = "kenobi",
        }), Ct);

    private async Task<HttpClient> SignedInAsync(string userName)
    {
        await factory.CreateUserAsync(userName);
        var client = factory.CreateBrowser();
        var token = await SignInAsync(userName, AccountFixture.StrongPassword);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", (await JsonAsync(token)).GetProperty("access_token").GetString());
        return client;
    }

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, string current, string next)
        => client.PostAsJsonAsync(Path, new { currentPassword = current, newPassword = next }, Ct);

    [Fact]
    public async Task The_new_password_signs_in_and_the_old_one_does_not()
    {
        var client = await SignedInAsync("own-password");

        var changed = await ChangeAsync(client, AccountFixture.StrongPassword, NewPassword);

        changed.StatusCode.Should().Be(HttpStatusCode.NoContent);
        changed.Headers.CacheControl!.NoStore.Should().BeTrue();
        (await SignInAsync("own-password", AccountFixture.StrongPassword)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await SignInAsync("own-password", NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Says_whether_the_current_or_the_new_password_is_the_problem()
    {
        var client = await SignedInAsync("own-password-errors");

        var wrong = await ChangeAsync(client, "not-the-password", NewPassword);
        var weak = await ChangeAsync(client, AccountFixture.StrongPassword, "short");

        wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await JsonAsync(wrong)).GetProperty("error").GetString().Should().Be("wrong_current_password");
        weak.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await JsonAsync(weak)).GetProperty("error").GetString().Should().Be("weak_password");
    }

    [Fact]
    public async Task The_eleventh_attempt_in_the_window_is_refused_and_anonymous_callers_too()
    {
        var client = await SignedInAsync("own-password-limit");
        for (var attempt = 0; attempt < 10; attempt++)
            (await ChangeAsync(client, AccountFixture.StrongPassword, "short")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var eleventh = await ChangeAsync(client, AccountFixture.StrongPassword, NewPassword);
        var anonymous = await ChangeAsync(factory.CreateBrowser(), AccountFixture.StrongPassword, NewPassword);

        eleventh.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await JsonAsync(eleventh)).GetProperty("error").GetString().Should().Be("too_many_attempts");
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
