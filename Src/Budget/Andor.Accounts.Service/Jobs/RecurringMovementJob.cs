using Andor.Accounts.Application.Movements;
using Andor.Accounts.Domain.Accounts.ValueObjects;

namespace Andor.Accounts.Service.Jobs;

/// <summary>
/// Daily: for every account with an active recurrence, keeps the planned movements of the next 3 months and realizes
/// the card purchases whose day arrived. Idempotent (recurrence + month), so several replicas only repeat work.
/// </summary>
public sealed class RecurringMovementJob(IServiceScopeFactory scopes, ILogger<RecurringMovementJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(3), stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var changed = await RunAsync(stoppingToken);
                    logger.LogInformation("Recurring movements: {Changed} movements created or realized", changed);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Recurring movements job failed; retrying on the next run");
                }

                await Task.Delay(TimeSpan.FromHours(24), stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown: the stopping token was cancelled.
        }
    }

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var queries = scope.ServiceProvider.GetRequiredService<IRecurringMovementQueries>();
        var service = scope.ServiceProvider.GetRequiredService<IRecurringMovementsService>();
        var total = 0;
        foreach (var accountId in await queries.AccountsWithActiveAsync(cancellationToken))
        {
            try
            {
                total += await service.GenerateAsync(AccountId.Load(accountId), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Recurring movements failed for account {AccountId}", accountId);
            }
        }

        return total;
    }
}
