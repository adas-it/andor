using Andor.Tasks.Service.Controllers;

namespace Andor.Tasks.Domain.Tests;

public class WeatherForecastControllerTests
{
    private static readonly string[] KnownSummaries = ["Arroz", "Abroba"];

    [Fact]
    public void Get_ReturnsFiveForecastsOnConsecutiveDays()
    {
        var controller = new WeatherForecastController();

        var forecasts = controller.Get().ToList();

        forecasts.Should().HaveCount(5);
        forecasts.Select(f => f.Date.DayNumber).Zip(forecasts.Skip(1).Select(f => f.Date.DayNumber))
            .Should().OnlyContain(pair => pair.Second - pair.First == 1);
    }

    [Fact]
    public void Get_ReturnsTemperaturesInRangeAndKnownSummaries()
    {
        var controller = new WeatherForecastController();

        var forecasts = controller.Get().ToList();

        forecasts.Should().OnlyContain(f => f.TemperatureC >= -20 && f.TemperatureC < 55);
        forecasts.Should().OnlyContain(f => f.Summary != null && KnownSummaries.Contains(f.Summary));
    }
}
