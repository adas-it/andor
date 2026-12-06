using System.Net;
using System.Net.Http.Json;
using Andor.Tasks.Service;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Andor.Tasks.ComponentTests;

public class WeatherForecastEndpointTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public WeatherForecastEndpointTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Get_WeatherForecast_ReturnsFiveForecasts()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/WeatherForecast", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var forecasts = await response.Content.ReadFromJsonAsync<List<WeatherForecast>>(TestContext.Current.CancellationToken);
        forecasts.Should().HaveCount(5);
    }

    [Fact]
    public async Task Get_UnknownRoute_ReturnsNotFound()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/does-not-exist", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
