using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry.Metrics;

namespace Andor.Foundation.Infrastructure.Tests;

public class AzureTelemetryCostTests
{
    [Theory]
    [InlineData("System.Net.Http", "http.client.open_connections", true)]
    [InlineData("System.Runtime", "dotnet.gc.collections", true)]
    [InlineData("Microsoft.AspNetCore.Server.Kestrel", "kestrel.active_connections", true)]
    [InlineData("System.Net.Http", "http.client.request.duration", false)]
    [InlineData("Microsoft.AspNetCore.Hosting", "http.server.request.duration", false)]
    [InlineData("Andor.Budget", "movements.created", false)]
    public void OnlyRequestDurationsAreKeptFromThePlatformMetrics(string meterName, string instrumentName, bool dropped)
    {
        using var meter = new Meter(meterName);
        var instrument = meter.CreateCounter<int>(instrumentName);

        var configuration = AzureTelemetryCost.Metrics(instrument);

        Assert.Equal(dropped, ReferenceEquals(configuration, MetricStreamConfiguration.Drop));
    }

    [Fact]
    public void TheNoisyCategoriesAreLimitedToWarnings()
    {
        var services = new ServiceCollection().AddLogging(logging => logging.LimitAzureLogs()).BuildServiceProvider();

        var rules = services.GetRequiredService<IOptions<LoggerFilterOptions>>().Value.Rules;

        foreach (var category in AzureTelemetryCost.NoisyCategories)
            Assert.Contains(rules, r => r.CategoryName == category && r.LogLevel == LogLevel.Warning && r.ProviderName is not null);
    }
}
