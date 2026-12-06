using Andor.Tasks.Service;

namespace Andor.Tasks.Domain.Tests;

public class WeatherForecastTests
{
    [Fact]
    public void TemperatureF_AtFreezingPoint_Is32()
    {
        var forecast = new WeatherForecast { TemperatureC = 0 };

        forecast.TemperatureF.Should().Be(32);
    }

    [Fact]
    public void TemperatureF_RisesWithTemperatureC()
    {
        var cold = new WeatherForecast { TemperatureC = 0 };
        var warm = new WeatherForecast { TemperatureC = 30 };

        warm.TemperatureF.Should().BeGreaterThan(cold.TemperatureF);
    }

    [Fact]
    public void Properties_KeepTheAssignedValues()
    {
        var date = new DateOnly(2026, 12, 6);

        var forecast = new WeatherForecast { Date = date, TemperatureC = 7, Summary = "Mild" };

        forecast.Date.Should().Be(date);
        forecast.TemperatureC.Should().Be(7);
        forecast.Summary.Should().Be("Mild");
    }
}
