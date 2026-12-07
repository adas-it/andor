using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.ComponentTests.Common;

namespace Andor.Onboarding.ComponentTests;

/// <summary>The e-mailed code: resending after a wrong one (#245) and the limit of wrong attempts (#284).</summary>
public sealed class SignupCodeTests(InviteSignupApiFactory factory) : IClassFixture<InviteSignupApiFactory>
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static async Task<int> ErrorCodeAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var code = body.RootElement.GetProperty("errors").EnumerateArray().First().GetProperty("code");
        return code.ValueKind == JsonValueKind.Number ? code.GetInt32() : code.GetProperty("value").GetInt32();
    }

    private static Task<HttpResponseMessage> StartAsync(HttpClient client, string email) => client.PostAsJsonAsync(
        "v1/Onboarding/start", new { name = "Maria Silva", email, preferredLanguage = "en" }, ComponentTestJson.Options, Ct);

    // letters never match a numeric code
    private static Task<HttpResponseMessage> VerifyWrongAsync(HttpClient client, string email) => client.PostAsJsonAsync(
        "v1/Onboarding/verify",
        new { email, code = "abcdef", preferredLanguage = "en", optIn = new { marketing = false, termsAndConditions = true, privacyPolicy = true } },
        ComponentTestJson.Options, Ct);

    [Fact]
    public async Task AfterAWrongCode_ANewOneCanBeRequested_AndTheAttemptsAreLimited()
    {
        using var client = factory.CreateClient();
        var email = $"code-{Guid.NewGuid():N}@example.com";
        (await StartAsync(client, email)).IsSuccessStatusCode.Should().BeTrue();

        (await ErrorCodeAsync(await VerifyWrongAsync(client, email))).Should().Be(13_001);
        (await StartAsync(client, email)).IsSuccessStatusCode.Should().BeTrue();

        for (var attempt = 0; attempt < 5; attempt++)
        {
            (await ErrorCodeAsync(await VerifyWrongAsync(client, email))).Should().Be(13_001);
        }

        (await ErrorCodeAsync(await VerifyWrongAsync(client, email))).Should().Be(13_012);
    }
}
