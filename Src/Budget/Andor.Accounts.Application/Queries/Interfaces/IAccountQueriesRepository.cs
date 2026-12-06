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
    /// The account with only the asked parts loaded, the rest stays empty (a read that needs the whole aggregate uses
    /// <c>GetByIdAsync</c>). Null when the account does not exist or is soft deleted.
    /// </summary>
    Task<Account?> GetPartialAsync(AccountId id, AccountParts parts, CancellationToken cancellationToken);

    /// <summary>
    /// Like <see cref="GetPartialAsync"/>, but also null when <paramref name="userId"/> is not a member of the account:
    /// the membership is checked in the same query.
    /// </summary>
    Task<Account?> GetPartialForMemberAsync(AccountId id, Guid userId, AccountParts parts, CancellationToken cancellationToken);

    /// <summary>
    /// The first and the last date of the (not deleted) movements of each account, in one query. An account without
    /// movements has no entry.
    /// </summary>
    Task<IReadOnlyDictionary<AccountId, MovementDateRange>> GetMovementDateRangesAsync(IReadOnlyCollection<AccountId> accounts,
        CancellationToken cancellationToken);

    /// <summary>True when the account exists (is not soft deleted) and <paramref name="member"/> is one of its members.</summary>
    Task<bool> IsMemberOfAccountAsync(AccountId account, Guid member, CancellationToken cancellationToken);

    /// <summary>Movements (not deleted) per payment method id.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountMovementsByPaymentMethodAsync(AccountId account, CancellationToken cancellationToken);

    /// <summary>Sum of the expense movements (not deleted) paid with the method between two dates (inclusive).</summary>
    Task<decimal> SumExpensesAsync(AccountId account, Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId paymentMethodId,
        DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
