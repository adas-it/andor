using Andor.ConfigVault.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Andor.ConfigVault.Binder;

/// <summary>Looks for expiring secrets shortly after start and then twice a day.</summary>
public sealed class VaultExpiryAlertWorker(IServiceScopeFactory scopes, ILogger<VaultExpiryAlertWorker> logger)
    : BackgroundService
{
    public TimeSpan FirstDelay { get; init; } = TimeSpan.FromMinutes(2);

    public TimeSpan Interval { get; init; } = TimeSpan.FromHours(12);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = FirstDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
            delay = Interval;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<VaultExpiryAlertService>().RunAsync(stoppingToken)
                    .ConfigureAwait(false);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "The expiry warnings could not be sent.");
            }
        }
    }
}
