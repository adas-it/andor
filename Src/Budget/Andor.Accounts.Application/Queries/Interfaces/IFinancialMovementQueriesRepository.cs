using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Foundation.Application.Queries;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.FinancialMovements.Repositories;

public interface IFinancialMovementQueriesRepository :
    ISearchableRepository<FinancialMovement, FinancialMovementId, SearchInput>
{
    Task<List<FinancialMovement>> GetAllFinancialMovementsByMonth(AccountId accountId, Month month, Year year, CancellationToken cancellationToken);

    /// <summary>The month's movements by date, with the deleted ones (trash) when asked.</summary>
    Task<List<FinancialMovement>> GetMonthAsync(AccountId accountId, int year, int month, bool includeDeleted, CancellationToken cancellationToken);

    /// <summary>A movement with lines, including a deleted one.</summary>
    Task<FinancialMovement?> GetAnyAsync(AccountId accountId, FinancialMovementId id, CancellationToken cancellationToken);

    /// <summary>Credit purchases (not deleted) of a card in the invoice of year/month.</summary>
    Task<List<FinancialMovement>> GetInvoicePurchasesAsync(AccountId accountId, Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId cardId,
        int year, int month, CancellationToken cancellationToken);

    /// <summary>Invoice purchase counts per (card, year, month) for the given invoices.</summary>
    Task<Dictionary<(Guid CardId, int Year, int Month), int>> CountInvoicePurchasesAsync(AccountId accountId,
        IReadOnlyCollection<(Guid CardId, int Year, int Month)> invoices, CancellationToken cancellationToken);

    Task<List<FinancialMovementEvent>> GetEventsAsync(FinancialMovementId id, CancellationToken cancellationToken);

    /// <summary>Movements (not deleted) since <paramref name="since"/> whose name contains <paramref name="term"/>, newest first.</summary>
    Task<List<FinancialMovement>> SearchByNameAsync(AccountId accountId, string term, DateTime since, int take,
        CancellationToken cancellationToken);
}
