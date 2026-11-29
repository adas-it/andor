using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Foundation.Application.Queries;

namespace Andor.Accounts.Application.Interfaces;

public interface IAccountQueriesRepository :
    ISearchableRepository<Account, AccountId, SearchInput>
{
    Task<bool> IsMemberOfAccountAsync(AccountId account, Guid member, CancellationToken cancellationToken);

    /// <summary>Movements (not deleted) per payment method id.</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountMovementsByPaymentMethodAsync(AccountId account, CancellationToken cancellationToken);

    /// <summary>Sum of the expense movements (not deleted) paid with the method between two dates (inclusive).</summary>
    Task<decimal> SumExpensesAsync(AccountId account, Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId paymentMethodId,
        DateOnly from, DateOnly to, CancellationToken cancellationToken);
}
