using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Subscriptions.Contracts.Requests;
using Andor.Subscriptions.Contracts.Responses;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>Test-support endpoint the e2e suite uses to put its own test users on a plan (work item #105).</summary>
public sealed class TestSupportControllerTests : IAsyncLifetime
{
    private const string Path = "v1/test-support/me/plan";

    private readonly SubscriptionsApiFactory _factory = new();
    private WebApplicationFactory<Program>? _enabled;

    public ValueTask InitializeAsync()
    {
        _enabled = _factory.WithWebHostBuilder(builder => builder.UseSetting("TestSupport:Enabled", "true"));
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        if (_enabled is not null)
        {
            await _enabled.DisposeAsync();
        }

        await _factory.DisposeAsync();
    }

    private static HttpClient As(WebApplicationFactory<Program> factory, Guid userId, string? email)
    {
        var client = factory.CreateClient();
        client.SetTestUser(new TestUser(userId, "Users"));
        if (email is not null)
        {
            client.SetTestEmail(email);
        }

        return client;
    }

    private static string TestEmail() => $"e2e+{Guid.NewGuid():N}@familybudget.test";

    [Fact]
    public async Task SetMyPlan_IsNotFound_WhenTestSupportIsOff()
    {
        using var client = As(_factory, Guid.NewGuid(), TestEmail());

        var response = await client.PutAsJsonAsync(Path, new GrantSubscriptionInput("plus", null), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SetMyPlan_PutsTheTestUserOnThePlan()
    {
        var userId = Guid.NewGuid();
        using var client = As(_enabled!, userId, TestEmail());

        var response = await client.PutAsJsonAsync(Path, new GrantSubscriptionInput("plus", null), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadAsync<EntitlementsOutput>(response)).Plan.Code.Should().Be("plus");
        var mine = await ReadAsync<EntitlementsOutput>(await client.GetAsync("v1/me/plan", TestContext.Current.CancellationToken));
        mine.UserId.Should().Be(userId);
        mine.Plan.Code.Should().Be("plus");
    }

    [Fact]
    public async Task SetMyPlan_CanMoveTheUserBackToTheFreePlan()
    {
        using var client = As(_enabled!, Guid.NewGuid(), TestEmail());
        (await client.PutAsJsonAsync(Path, new GrantSubscriptionInput("plus", null), ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();

        var response = await client.DeleteAsync(Path, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadAsync<EntitlementsOutput>(await client.GetAsync("v1/me/plan", TestContext.Current.CancellationToken))).Plan.Code.Should().Be("free");
    }

    [Theory]
    [InlineData("maria@example.com")]
    [InlineData(null)]
    public async Task SetMyPlan_IsForbidden_ForUsersOutsideTheTestDomain(string? email)
    {
        using var client = As(_enabled!, Guid.NewGuid(), email);

        var response = await client.PutAsJsonAsync(Path, new GrantSubscriptionInput("plus", null), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ResetMyPlan_IsForbidden_ForUsersOutsideTheTestDomain()
    {
        using var client = As(_enabled!, Guid.NewGuid(), "maria@example.com");

        (await client.DeleteAsync(Path, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SetMyPlan_RequiresAuthentication()
    {
        using var client = _enabled!.CreateClient();
        client.SetAnonymous();

        var response = await client.PutAsJsonAsync(Path, new GrantSubscriptionInput("plus", null), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SetMyPlan_RejectsAnUnknownPlan()
    {
        using var client = As(_enabled!, Guid.NewGuid(), TestEmail());

        var response = await client.PutAsJsonAsync(Path, new GrantSubscriptionInput("platinum", null), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) where T : class
    {
        var body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue($"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<DefaultResponse<T>>(body, ComponentTestJson.Options)!.Data!;
    }
}
