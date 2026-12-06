using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Foundation.Application.Queries;

namespace Andor.Accounts.Application.Interfaces;

/// <summary>First and last movement date of an account.</summary>
public sealed record MovementDateRange(DateTime First, DateTime Last);

public interface IAccountQueriesRepository :
    ISearchableRepository<Account, AccountId, SearchInput>
{
    /// <summary>
    /// The first and the last date of the (not deleted) movements of each account, in one query. An account without
    /// movements has no entry.
    /// </summary>
    Task<IReadOnlyDictionary<AccountId, MovementDateRange>> GetMovementDateRangesAsync(IReadOnlyCollection<AccountId> accounts,
        CancellationToken cancellationToken);

    Task<bool> IsMemberOfAccountAsync(AccountId account, Guid member, CancellationToken cancellationToken);

    /// <summary>Movements (not deleted) per payment method id.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountMovementsByPaymentMethodAsync(AccountId account, CancellationToken cancellationToken);

    /// <summary>Sum of the expense movements (not deleted) paid with the method between two dates (inclusive).</summary>
    Task<decimal> SumExpensesAsync(AccountId account, Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId paymentMethodId,
        DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
