using Andor.Foundation.Infrastructure.Encryption;

namespace Andor.Accounts.Infrastructure;

/// <summary>The Accounts text columns kept encrypted (the converters of the configs); the backfill encrypts what was stored plain.</summary>
public static class EncryptedColumns
{
    public static readonly IReadOnlyCollection<EncryptedColumn> All =
    [
        new("Accounts", "FinancialMovement", "Name"),
        new("Accounts", "FinancialMovement", "Description"),
        new("Accounts", "FinancialMovement", "OriginDetail"),
        new("Accounts", "FinancialMovementLine", "Description"),
        new("Accounts", "FinancialMovementAttachment", "FileName"),
        new("Accounts", "FinancialMovementEvent", "FileName"),
        new("Accounts", "FinancialMovementEvent", "OriginDetail"),
        new("Accounts", "FinancialMovementEvent", "DiffsJson"),
        new("Accounts", "FinancialMovementEvent", "BeforeJson"),
        new("Accounts", "RecurringMovement", "Name"),
        new("Accounts", "RecurringMovement", "Description"),
        new("Accounts", "RecurringMovement", "LinesJson"),
        new("Accounts", "Category", "Name"),
        new("Accounts", "SubCategory", "Name"),
        new("Accounts", "PaymentMethod", "Last4"),
        new("Accounts", "AccountEvent", "Subject"),
        new("Accounts", "AccountEvent", "Meta"),
        new("Accounts", "AssistantSession", "Title"),
        new("Accounts", "AssistantSession", "MessagesJson"),
        new("Accounts", "AiDraft", "ProposalJson"),
        new("Accounts", "DocumentReading", "FileName"),
        new("Accounts", "DocumentReading", "ReadingJson"),
        new("Accounts", "DocumentReading", "ProposalJson"),
        new("Accounts", "DocumentRule", "Supplier"),
        new("Accounts", "DocumentRule", "SupplierTaxId"),
        new("Accounts", "DocumentRule", "Text"),
        new("Accounts", "DocumentRule", "ParamsJson"),
        new("Accounts", "BudgetArea", "Name"),
    ];
}
