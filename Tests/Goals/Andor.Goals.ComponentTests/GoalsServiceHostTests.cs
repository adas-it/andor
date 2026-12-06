using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Andor.Goals.ComponentTests;

public class GoalsServiceHostTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public GoalsServiceHostTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Get_WithoutCredentials_IsRejectedAsUnauthorized()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/does-not-exist", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
