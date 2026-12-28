using Andor.Accounts.Domain.Accounts;

namespace Andor.Accounts.Application.Queries;

public interface IAccountHistoryRetentionService
{
    /// <summary>Deletes the history older than <see cref="AccountEvent.RetentionMonths"/> months; returns how many events went away.</summary>
    Task<int> PurgeAsync(DateTime utcNow, CancellationToken cancellationToken);
}

public sealed class AccountHistoryRetentionService(IAccountHistoryQueries history) : IAccountHistoryRetentionService
{
    public Task<int> PurgeAsync(DateTime utcNow, CancellationToken cancellationToken)
        => history.PurgeAsync(utcNow.AddMonths(-AccountEvent.RetentionMonths), cancellationToken);
}
