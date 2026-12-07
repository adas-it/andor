using Andor.ConfigVault.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Andor.ConfigVault.Binder;

/// <summary>Looks for expiring secrets shortly after start and then twice a day.</summary>
internal sealed class VaultExpiryAlertWorker(IServiceScopeFactory scopes, ILogger<VaultExpiryAlertWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromMinutes(2);
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
            delay = TimeSpan.FromHours(12);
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
