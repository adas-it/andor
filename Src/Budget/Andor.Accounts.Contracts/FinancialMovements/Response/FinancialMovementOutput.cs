using Andor.Accounts.Contracts.FinancialMovementStatuses;
using Andor.Accounts.Contracts.MovementTypes;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Contracts.SubCategories.Responses;

namespace Andor.Accounts.Contracts.FinancialMovements.Response;

/// <summary>A movement of the list (spec "Lista de Movimentos" §3.3). The first fields are the old shape.</summary>
public record FinancialMovementOutput
{
    public Guid Id { get; set; }
    public DateTime Date { get; set; }
    public string? Description { get; set; }
    public decimal Value { get; set; }

    /// <summary>Simple movement only (null when split or an invoice payment).</summary>
    public SubCategoryOutput? SubCategory { get; set; }
    public MovementTypeOutput Type { get; set; } = new(0, string.Empty);
    public FinancialMovementStatusOutput Status { get; set; } = new(0, string.Empty);
    public PaymentMethodOutput PaymentMethod { get; set; } = new();

    public string Name { get; set; } = string.Empty;

    /// <summary><c>expense</c> | <c>income</c> | <c>transfer</c>.</summary>
    public string Kind { get; set; } = "expense";

    /// <summary>
    /// A card cash advance (<c>kind: card_cash_advance</c>, with its live fee) or the fee of one (<c>parentId</c>); null
    /// otherwise.
    /// </summary>
    public MovementTransferOutput? Transfer { get; set; }

    /// <summary>Response of the creation of a card cash advance only: the fee created with it.</summary>
    public Guid? FeeId { get; set; }

    /// <summary>Installments of a card cash advance only.</summary>
    public MovementAdvanceRepaymentOutput? AdvanceRepayment { get; set; }

    /// <summary><c>realized</c> | <c>planned</c>.</summary>
    public string StatusCode { get; set; } = "planned";

    /// <summary>The category in common (simple, or all lines in the same category); null otherwise.</summary>
    public MovementCategoryOutput? Category { get; set; }
    public MovementSplitOutput? Split { get; set; }
    public MovementInvoiceOutput? Invoice { get; set; }
    public bool IsInvoicePayment { get; set; }

    /// <summary>
    /// Spec avisos-limite §0.5: saved from an AI draft but the file did not fit in the storage quota — the movement is
    /// saved, the file is left out.
    /// </summary>
    public AttachmentSkippedOutput? AttachmentSkipped { get; set; }
    public int? InvoicePurchaseCount { get; set; }
    public MovementInstallmentOutput? Installment { get; set; }

    /// <summary>A purchase paid with more than one method: its payments in order. <c>value</c> is then the total.</summary>
    public List<MovementPaymentOutput>? Payments { get; set; }

    /// <summary>Set on every movement of a payslip.</summary>
    public MovementPayslipOutput? Payslip { get; set; }

    public MovementDiscountOutput? Discount { get; set; }

    /// <summary><c>value + discount.value</c> (the price on the receipt); null without a discount.</summary>
    public decimal? GrossValue { get; set; }

    /// <summary>On the credit of a cashback: the purchase it belongs to (lists show it on the purchase).</summary>
    public string? CashbackOf { get; set; }

    /// <summary>A credit on a card invoice.</summary>
    public MovementCardCreditOutput? CardCredit { get; set; }
    public bool IsRecurring { get; set; }

    /// <summary>Repetition rule metadata when this movement belongs to a recurrence; null otherwise.</summary>
    public MovementRepeatOutput? Repeat { get; set; }

    /// <summary>Planned: Larito marks it as realized on its date. When false, the person has to schedule it.</summary>
    public bool AutoRealize { get; set; }

    /// <summary><c>manual</c>, <c>mobile</c>, <c>recurrence</c>, <c>spreadsheet_import</c>, <c>pdf_import_ai</c>, <c>system</c>.</summary>
    public string Origin { get; set; } = "manual";
    public string? OriginDetail { get; set; }
    public List<MovementAttachmentOutput> Attachments { get; set; } = [];
    public MovementMemberOutput? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public MovementMemberOutput? LastEditedBy { get; set; }
    public DateTime? LastEditedAt { get; set; }
    public bool EditedByOther { get; set; }
    public MovementMemberOutput? DeletedBy { get; set; }
    public DateTime? DeletedAt { get; set; }
    public DateTime? PurgeAt { get; set; }
    public Guid? AssetId { get; set; }
    public int? AssetRole { get; set; }
    public Guid? GoalId { get; set; }
    public Guid? PlanningTaskId { get; set; }
}

public record MovementCategoryOutput(string Id, string Name, string? Icon, string? Color);

public record MovementSplitLineOutput(string SubCategoryId, string SubCategory, string CategoryId, string Category, decimal Value, string? Description);

public record MovementSplitOutput(int Count, List<MovementSplitLineOutput> Lines);

public record MovementInvoiceOutput(string CardId, int Year, int Month);

/// <summary>The transfer side of a movement: the kind, the advance's live fee, or (on the fee) the advance.</summary>
public record MovementTransferOutput(string Kind, string? FeeMovementId, string? ParentId)
{
    /// <summary>On the advance: its debt is paid by installments, so it is on no invoice.</summary>
    public bool RepaidInInstallments { get; init; }
}

/// <summary>On an installment of a cash advance: the advance and the part of it that this one gives back.</summary>
public record MovementAdvanceRepaymentOutput(string AdvanceId, decimal Principal);

/// <summary>
/// In the list, the main income of a payslip carries its deductions and what actually arrives (<c>Net</c>), and the
/// deductions do not come as rows of their own. Both are null on any other movement of the payslip.
/// </summary>
public record MovementPayslipOutput(string Id, decimal? Net = null, List<FinancialMovementOutput>? Deductions = null);

/// <summary>One payment of a purchase paid with more than one method; <c>Value</c> is all of it, and <c>Installments</c> the parts of a card payment in installments.</summary>
public record MovementPaymentOutput(string PaymentMethodId, string Name, decimal Value, int? Installments = null);

public record MovementInstallmentOutput(int Number, int Total, string? GroupId = null, decimal? GroupTotal = null);

public record MovementDiscountOutput(decimal Value, string Kind, DateOnly? ExpectedAt)
{
    /// <summary>Cashback only: <c>planned</c> until the money is confirmed, then <c>received</c>.</summary>
    public string? Status { get; init; }

    /// <summary>Cashback only: the movement of the money arriving (confirm it with the status endpoint).</summary>
    public string? CreditMovementId { get; init; }

    /// <summary>Cashback only: <c>invoice</c> when it lowers the card invoice; null: it enters the balance.</summary>
    public string? Destination { get; init; }
}

public record MovementCardCreditOutput(string Kind, string? OriginalPurchaseId, bool OffsetsExpense);

public record MovementMemberOutput(string UserId, string Name, string Initials);

public record MovementAttachmentOutput(string Id, string Kind, string FileName, string ContentType, long SizeBytes);

/// <summary>Totals of the list (§3.4): <c>month</c> ignores the filters, <c>filtered</c> follows them; deleted ones never count.</summary>
public record MovementsSummaryOutput(MovementsMonthSummary Month, MovementsFilteredSummary Filtered, MovementsAuditCounts AuditCounts);

public record MovementsMonthSummary(decimal Expenses, decimal Income, int Count, List<MovementsMemberTotal> ByMember)
{
    /// <summary>Transfers of the month (card cash advances): neither expenses nor income.</summary>
    public MovementsTransfersTotal Transfers { get; init; } = new(0, 0);

    /// <summary>Saved in discounts this month; never part of <see cref="Expenses"/> or <see cref="Income"/>.</summary>
    public decimal Savings { get; init; }
}

public record MovementsTransfersTotal(int Count, decimal Total);

public record MovementsMemberTotal(string UserId, string Name, decimal Expenses);

public record MovementsFilteredSummary(int Count, decimal Balance, decimal Invoice, decimal Planned);

public record MovementsAuditCounts(int EditedByOthers, int Deleted);

/// <summary>One purchase (or cash advance) of the invoice an invoice payment pays.</summary>
/// <summary>One category line of an installment.</summary>
public record InstallmentSeriesLineOutput(string SubCategoryId, decimal Value);

/// <summary>One live movement of an installment series.</summary>
public record InstallmentSeriesRowOutput(string Id, int Number, int Total, DateTime Date, decimal Value, MovementInvoiceOutput? Invoice,
    int StatusId, decimal? Principal = null)
{
    /// <summary>Its category lines, when the purchase is split: they add up to <c>Value</c>.</summary>
    public List<InstallmentSeriesLineOutput> Lines { get; init; } = [];

    /// <summary>The person chose its invoice.</summary>
    public bool InvoiceIsManual { get; init; }

    /// <summary>Its invoice was paid (card) or it is realized (other methods): only "all" edits change it.</summary>
    public bool Paid { get; init; }
}

public record InvoicePurchaseOutput(string Id, DateTime Date, string Name, string? Category, string? SubCategory, MovementMemberOutput? Member,
    decimal Value, string? SubCategoryIcon, string? SubCategoryColor)
{
    /// <summary><c>purchase</c> | <c>cash_advance</c> (no category).</summary>
    public string Kind { get; init; } = "purchase";
}

public record MovementHistoryDiffOutput(string Field, string? From, string? To, string? FromId, string? ToId);

/// <summary>One event of a movement's history, newest first.</summary>
public record MovementHistoryEventOutput(
    string Id,
    MovementMemberOutput? Actor,
    string Action,
    string Origin,
    string? OriginDetail,
    DateTime OccurredAt,
    List<MovementHistoryDiffOutput> Diffs,
    string? FileName,
    string? RevertOfEventId,
    bool CanRevert);

public record AttachmentSkippedOutput(decimal UsedMb, long LimitMb, decimal FileMb);

public record MovementRepeatOutput(
    Guid RecurrenceId,
    bool IsActive,
    DateOnly StartDate,
    DateOnly OccurrenceDate,
    string Unit,
    int Every,
    IReadOnlyList<int> Weekdays,
    string MonthBy,
    int? DayOfMonth,
    int? WeekOrdinal,
    DateOnly? EndDate,
    int? Count);
