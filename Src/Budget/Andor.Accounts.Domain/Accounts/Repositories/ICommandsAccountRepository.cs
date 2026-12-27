using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Foundation.Domain.SeedWork.CommandRepository;

namespace Andor.Accounts.Domain.Accounts.Repositories;

public interface ICommandsAccountRepository : ICommandRepository<Account, AccountId>
{
    Task UpsertFinancialMovement(FinancialMovement entity, CancellationToken cancellationToken);

    Task<FinancialMovement?> GetFinancialMovementByIdAsync(FinancialMovementId id, CancellationToken cancellationToken);

    /// <summary>The children of a movement (the fee of a card cash advance), deleted ones included.</summary>
    Task<IReadOnlyList<FinancialMovement>> GetChildMovementsAsync(FinancialMovementId parentId, CancellationToken cancellationToken);

    /// <summary>The movements of an installment purchase, the deleted ones included.</summary>
    Task<IReadOnlyList<FinancialMovement>> InstallmentMovementsAsync(AccountId accountId, Guid groupId, CancellationToken cancellationToken);

    /// <summary>The live movements on a card's invoices (purchases, refunds, installments), to recalculate them.</summary>
    Task<IReadOnlyList<FinancialMovement>> CardInvoiceMovementsAsync(AccountId accountId, PaymentMethodId cardId,
        CancellationToken cancellationToken);

    /// <summary>The invoices of a card that already have a realized payment.</summary>
    /// <summary>The invoices of the card whose payments add up to their total.</summary>
    Task<IReadOnlySet<InvoicePeriod.Invoice>> SettledInvoicesAsync(AccountId accountId, PaymentMethodId cardId,
        CancellationToken cancellationToken);

    Task<IReadOnlySet<InvoicePeriod.Invoice>> PaidInvoicesAsync(AccountId accountId, PaymentMethodId cardId,
        CancellationToken cancellationToken);

    /// <summary>Whether the user is a member of any account (the personal account was already provisioned).</summary>
    Task<bool> UserHasAnyAccountAsync(Guid userId, CancellationToken cancellationToken);


    void AddAttachment(FinancialMovementAttachment attachment);

    void AddImportBatch(Andor.Accounts.Domain.Imports.ImportBatch batch);

    void AddUpgradeRequest(UpgradeRequest request);

    /// <summary>The latest request of a member for a reason, for the 7-day antiflood.</summary>
    Task<UpgradeRequest?> LastUpgradeRequestAsync(AccountId accountId, Guid requestedBy, string reason, CancellationToken cancellationToken);

    void AddRecurrence(Andor.Accounts.Domain.RecurringMovements.RecurringMovement recurrence);

    /// <summary>Marks a changed recurrence to be saved (the persist runs with manual state management).</summary>
    void UpdateRecurrence(Andor.Accounts.Domain.RecurringMovements.RecurringMovement recurrence);

    Task<Andor.Accounts.Domain.RecurringMovements.RecurringMovement?> GetRecurrenceAsync(Guid recurrenceId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Andor.Accounts.Domain.RecurringMovements.RecurringMovement>> ActiveRecurrencesAsync(AccountId accountId,
        CancellationToken cancellationToken);

    /// <summary>Every movement of a recurrence, deleted ones included (a deleted month is not generated again).</summary>
    /// <summary>Every movement of a payslip, deleted ones included.</summary>
    Task<IReadOnlyList<FinancialMovement>> PayslipMovementsAsync(AccountId accountId, Guid payslipId, CancellationToken cancellationToken);
    Task<IReadOnlyList<FinancialMovement>> RecurrenceMovementsAsync(Guid recurrenceId, CancellationToken cancellationToken);

    /// <summary>The planned movements set to realize themselves whose day has come (<see cref="FinancialMovement.IsDueForAutoRealize"/>).</summary>
    Task<IReadOnlyList<FinancialMovement>> AutoRealizableMovementsAsync(AccountId accountId, DateOnly today, CancellationToken cancellationToken);

    void RemoveAttachment(FinancialMovementAttachment attachment);

    Task<FinancialMovementAttachment?> GetAttachmentAsync(Guid attachmentId, CancellationToken cancellationToken);

    /// <summary>History of a movement, newest first.</summary>
    Task<IReadOnlyList<FinancialMovementEvent>> GetMovementEventsAsync(FinancialMovementId movementId, CancellationToken cancellationToken);

    /// <summary>Movements (not deleted) of the account using any of the subcategories, or the payment method.</summary>
    Task<long> CountMovementsAsync(AccountId accountId,
        IReadOnlyCollection<Andor.Accounts.Domain.SubCategories.ValueObjects.SubCategoryId>? subCategoryIds,
        Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId? paymentMethodId,
        CancellationToken cancellationToken);

    /// <summary>
    /// The movements in the trash (still restorable at <paramref name="utcNow"/>) using any of the subcategories, or the
    /// payment method, with the ones that are only restored together with them (parent and children).
    /// </summary>
    Task<IReadOnlyList<FinancialMovement>> TrashedMovementsAsync(AccountId accountId,
        IReadOnlyCollection<Andor.Accounts.Domain.SubCategories.ValueObjects.SubCategoryId>? subCategoryIds,
        Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId? paymentMethodId,
        DateTime utcNow, CancellationToken cancellationToken);
}
