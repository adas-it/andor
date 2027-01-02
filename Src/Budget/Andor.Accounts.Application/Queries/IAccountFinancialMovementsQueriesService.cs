using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Application.Queries;

public interface IAccountFinancialMovementsQueriesService
{
    Task<ApplicationResult<ListFinancialMovementsOutput?>> GetByAccountIdAndFinancialMovementAsync(ListFinancialMovementsQuery query, CancellationToken cancellationToken);
    Task<ApplicationResult<FinancialMovementOutput?>> GetByAccountIdAndFinancialMovementIdAsync(AccountId accountId, FinancialMovementId financialMovementId, CancellationToken cancellationToken);

    /// <summary>The incomes (largest first) and then the deductions of the payslip of a movement; empty for any other movement.</summary>
    Task<ApplicationResult<List<FinancialMovementOutput>?>> GetPayslipAsync(AccountId accountId, FinancialMovementId financialMovementId, CancellationToken cancellationToken);

    /// <summary>The purchases of the invoice an invoice payment pays.</summary>
    Task<ApplicationResult<List<MovementInvoiceOutput>?>> GetPaidInvoicesAsync(AccountId accountId,
        Domain.PaymentMethods.ValueObjects.PaymentMethodId cardId, CancellationToken cancellationToken);
    Task<ApplicationResult<List<InstallmentSeriesRowOutput>?>> GetInstallmentSeriesAsync(AccountId accountId, FinancialMovementId financialMovementId, CancellationToken cancellationToken);
    Task<ApplicationResult<List<InvoicePurchaseOutput>?>> GetInvoicePurchasesAsync(AccountId accountId, FinancialMovementId financialMovementId, CancellationToken cancellationToken);

    /// <summary>History, newest first; <paramref name="canEdit"/> decides <c>canRevert</c>.</summary>
    Task<ApplicationResult<List<NameSuggestionOutput>?>> NameSuggestionsAsync(AccountId accountId, string? term,
        CancellationToken cancellationToken);

    Task<ApplicationResult<List<MovementHistoryEventOutput>?>> GetHistoryAsync(AccountId accountId, FinancialMovementId financialMovementId, bool canEdit, CancellationToken cancellationToken);
}
