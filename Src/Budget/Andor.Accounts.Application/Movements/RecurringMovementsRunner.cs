using Andor.Accounts.Domain.Accounts.ValueObjects;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Application.Movements;

/// <summary>The daily run of the recurrences: generates the movements of every account that has an active one.</summary>
public sealed class RecurringMovementsRunner(IRecurringMovementQueries queries, IRecurringMovementsService service,
    ILogger<RecurringMovementsRunner> logger)
{
    /// <summary>Returns how many movements changed. An account that fails is logged and does not stop the others.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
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
