using Andor.Accounts.Application.Movements;

namespace Andor.Accounts.Service.Jobs;

/// <summary>
/// Larito's morning run (once a day, at <c>PlannedMovements:RunAtUtc</c>, default 10:00 UTC): realizes the planned movements
/// set to realize themselves and sends the two notices (see <see cref="PlannedMovementsRunner"/>). Idempotent, so several
/// replicas only repeat work.
/// </summary>
public sealed class PlannedMovementsJob(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<PlannedMovementsJob> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var at = TimeOnly.TryParse(configuration["PlannedMovements:RunAtUtc"], out var parsed) ? parsed : new TimeOnly(10, 0);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var now = DateTime.UtcNow;
                await Task.Delay(PlannedMovementsRunner.NextRun(now, at) - now, stoppingToken);
                try
                {
                    var result = await RunAsync(stoppingToken);
                    logger.LogInformation("Planned movements: {Realized} realized, {Listed} listed as due soon", result.Realized, result.Listed);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Planned movements job failed; retrying on the next run");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown: the stopping token was cancelled.
        }
    }

    public async Task<PlannedMovementsRunResult> RunAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<PlannedMovementsRunner>()
            .RunAsync(DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);
    }
}
