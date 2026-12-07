using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;

namespace Microsoft.Extensions.Hosting;

/// <summary>
/// What is sent to Azure Monitor, which charges by volume. Local runs (OTLP, console) are not affected.
/// </summary>
public static class AzureTelemetryCost
{
    /// <summary>Written at Information level on every request, and rarely read.</summary>
    public static readonly IReadOnlyList<string> NoisyCategories =
    [
        "Microsoft.EntityFrameworkCore.Database.Command",
        "OpenIddict",
        "System.Net.Http.HttpClient",
        "Polly",
    ];

    /// <summary>
    /// Of the metrics of the platform (runtime, Kestrel, connection pools) only the request durations are kept. Metrics of
    /// other meters are untouched.
    /// </summary>
    public static MetricStreamConfiguration? Metrics(Instrument instrument)
    {
        var meter = instrument.Meter.Name;
        var platform = meter.StartsWith("System.", StringComparison.Ordinal)
            || meter.StartsWith("Microsoft.", StringComparison.Ordinal)
            || meter.StartsWith("OpenTelemetry.Instrumentation.", StringComparison.Ordinal);

        return platform && instrument.Name is not ("http.server.request.duration" or "http.client.request.duration")
            ? MetricStreamConfiguration.Drop
            : null;
    }

    public static ILoggingBuilder LimitAzureLogs(this ILoggingBuilder logging)
    {
        foreach (var category in NoisyCategories)
            logging.AddFilter<OpenTelemetryLoggerProvider>(category, LogLevel.Warning);
        return logging;
    }
}
