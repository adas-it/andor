using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Foundation.Application.Queries;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.FinancialMovements.Repositories;

public sealed record CashbackCreditState(Guid Id, bool Received);

public interface IFinancialMovementQueriesRepository :
    ISearchableRepository<FinancialMovement, FinancialMovementId, SearchInput>
{
    Task<List<FinancialMovement>> GetAllFinancialMovementsByMonth(AccountId accountId, Month month, Year year, CancellationToken cancellationToken);

    /// <summary>The month's movements by date, with the deleted ones (trash) when asked.</summary>
    Task<List<FinancialMovement>> GetMonthAsync(AccountId accountId, int year, int month, bool includeDeleted, CancellationToken cancellationToken);

    /// <summary>A movement with lines, including a deleted one.</summary>
    Task<FinancialMovement?> GetAnyAsync(AccountId accountId, FinancialMovementId id, CancellationToken cancellationToken);

    /// <summary>The live cashback credit of each purchase that has one.</summary>
    Task<Dictionary<Guid, CashbackCreditState>> CashbackCreditsAsync(IReadOnlyCollection<Guid> purchaseIds, CancellationToken cancellationToken);

    /// <summary>The live payments of each split purchase of the given movements, the purchase's first: root id → (method id, value).</summary>
    Task<Dictionary<Guid, List<(Guid PaymentMethodId, decimal Value, int? Installments)>>> SplitPaymentsAsync(IReadOnlyCollection<Guid> rootIds,
        CancellationToken cancellationToken);

    /// <summary>What each installment purchase adds up to (its live movements).</summary>
    Task<Dictionary<Guid, decimal>> InstallmentTotalsAsync(IReadOnlyCollection<Guid> groupIds, CancellationToken cancellationToken);

    /// <summary>The live movements of a payslip.</summary>
    Task<List<FinancialMovement>> PayslipAsync(AccountId accountId, Guid payslipId, CancellationToken cancellationToken);

    /// <summary>The live movements of an installment series, in order.</summary>
    Task<List<FinancialMovement>> InstallmentSeriesAsync(AccountId accountId, Guid groupId, CancellationToken cancellationToken);

    /// <summary>The invoices of the card that have a realized payment.</summary>
    Task<IReadOnlySet<Domain.PaymentMethods.InvoicePeriod.Invoice>> SettledInvoicesAsync(AccountId accountId,
        Domain.PaymentMethods.ValueObjects.PaymentMethodId cardId, CancellationToken cancellationToken);

    /// <summary>The live installments of a card cash advance, in order.</summary>
    Task<List<FinancialMovement>> AdvanceRepaymentsAsync(AccountId accountId, FinancialMovementId advanceId,
        CancellationToken cancellationToken);

    /// <summary>The live child (the fee) of each given movement that has one: parent id → child id.</summary>
    Task<Dictionary<Guid, Guid>> LiveChildrenAsync(IReadOnlyCollection<Guid> parentIds, CancellationToken cancellationToken);

    /// <summary>Movements (not deleted) on a card's invoice of year/month: purchases and cash advances.</summary>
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
