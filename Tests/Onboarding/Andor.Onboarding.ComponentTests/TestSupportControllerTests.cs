using System.Net;
using System.Net.Http.Json;
using Andor.ComponentTests.Common;
using Andor.Onboarding.Contracts.Requests;
using Andor.Onboarding.RestApi;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Andor.Onboarding.ComponentTests;

/// <summary>Test-support endpoints used by the e2e suite to read the sign-up code (work item #105).</summary>
public sealed class TestSupportControllerTests : IClassFixture<OnboardingApiFactory>
{
    private readonly OnboardingApiFactory _factory;

    public TestSupportControllerTests(OnboardingApiFactory factory)
    {
        _factory = factory;
    }

    private HttpClient EnabledClient()
        => _factory.WithWebHostBuilder(builder => builder.UseSetting("TestSupport:Enabled", "true")).CreateClient();

    private static string TestEmail() => $"e2e+{Guid.NewGuid():N}@familybudget.test";

    [Fact]
    public async Task SignupCode_IsNotFound_WhenTestSupportIsOff()
    {
        using var client = _factory.CreateClient();
        var email = TestEmail();
        (await client.PostAsJsonAsync("v1/Onboarding/start", new StartSignupInput("E2E", email, "en"), ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();

        var response = await client.GetAsync($"v1/test-support/signup-code?email={Uri.EscapeDataString(email)}", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SignupCode_ReturnsTheCode_ThatTheRealVerifyAccepts()
    {
        using var client = EnabledClient();
        var email = TestEmail();
        (await client.PostAsJsonAsync("v1/Onboarding/start", new StartSignupInput("E2E", email, "en"), ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();

        var response = await client.GetAsync($"v1/test-support/signup-code?email={Uri.EscapeDataString(email)}", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        var code = (await response.Content.ReadFromJsonAsync<SignupCodeOutput>(ComponentTestJson.Options, TestContext.Current.CancellationToken))!.Code;
        code.Should().MatchRegex("^[0-9]{6}$");

        var verify = await client.PostAsJsonAsync("v1/Onboarding/verify",
            new VerifySignupInput(email, code, "en", new OptIn(false, true, true)), ComponentTestJson.Options, TestContext.Current.CancellationToken);
        verify.StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.GetAsync($"v1/test-support/signup-code?email={Uri.EscapeDataString(email)}", TestContext.Current.CancellationToken)).StatusCode
            .Should().Be(HttpStatusCode.NotFound, "a verified sign-up has no pending code");
    }

    [Theory]
    [InlineData("ada@example.com")]
    [InlineData("@familybudget.test")]
    [InlineData("")]
    public async Task SignupCode_RejectsEmailsOutsideTheTestDomain(string email)
    {
        using var client = EnabledClient();

        var response = await client.GetAsync($"v1/test-support/signup-code?email={Uri.EscapeDataString(email)}", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
