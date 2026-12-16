using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Infrastructure;

/// <summary>A job that cleans something once an hour, after a start delay; a failed run is logged and tried again on the next one.</summary>
public abstract class HourlyCleanupJob(ILogger logger, TimeSpan startDelay) : BackgroundService
{
    protected abstract string Name { get; }

    protected abstract Task CleanOnceAsync(CancellationToken cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(startDelay, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await CleanOnceAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "{Job} failed; retrying on the next run", Name);
                }

                await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown: the stopping token was cancelled.
        }
    }
}
