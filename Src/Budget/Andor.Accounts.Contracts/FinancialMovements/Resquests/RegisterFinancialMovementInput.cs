namespace Andor.Accounts.Contracts.FinancialMovements.Resquests;

/// <summary>Fields of a movement, shared by POST and PUT.</summary>
public record MovementFieldsInput
{
    public DateTime Date { get; set; }

    /// <summary>As it appears on the statement (≤ 120). Old clients send only the description, used as the name.</summary>
    public string? Name { get; set; }

    public string? Description { get; set; }
    public decimal Value { get; set; }

    /// <summary>Simple movement. Leave empty when <see cref="Lines"/> is sent or for an invoice payment.</summary>
    public Guid? SubCategoryId { get; set; }

    /// <summary>Split movement: 2–20 lines adding up to <see cref="Value"/>.</summary>
    public List<MovementLineInput>? Lines { get; set; }

    public int StatusId { get; set; }
    public Guid PaymentMethodId { get; set; }
    public Guid AccountId { get; set; }

    /// <summary>Credit purchase (computed from the card's closing day when absent) or the invoice an invoice payment pays.</summary>
    public MovementInvoiceInput? Invoice { get; set; }

    /// <summary>Invoice payment: the card being paid.</summary>
    public Guid? InvoiceCardId { get; set; }

    public MovementInstallmentInput? Installment { get; set; }
    public Guid? RecurrenceId { get; set; }

    /// <summary>"Repeat every month". On an edit: true starts, false stops (from this month), null keeps.</summary>
    public bool? RepeatMonthly { get; set; }

    /// <summary>Calendar repetition rule (week, month, or year). Null when not set or unchanged.</summary>
    public MovementRepeatInput? Repeat { get; set; }

    /// <summary>Edit of a recurring movement: "este e os próximos" (true) or "só este" (false).</summary>
    public bool ApplyToFuture { get; set; }

    /// <summary>
    /// <c>expense</c> | <c>income</c> | <c>transfer</c>. Optional: without it the type comes from the subcategory or lines.
    /// <c>transfer</c> needs <see cref="TransferKind"/>. On an edit the type cannot change (sent different: refused).
    /// </summary>
    public string? Type { get; set; }

    /// <summary><c>card_cash_advance</c> (with <c>type: transfer</c>). Cannot change on an edit.</summary>
    public string? TransferKind { get; set; }

    /// <summary>
    /// What was not paid of a purchase; <see cref="Value"/> stays the amount paid. Absent or null: no discount (on an
    /// edit, removes it).
    /// </summary>
    public MovementDiscountInput? Discount { get; set; }

    /// <summary>A credit on the card of <see cref="PaymentMethodId"/>; the category decides whether it is income or takes off spending.</summary>
    public MovementCardCreditInput? CardCredit { get; set; }

    /// <summary>
    /// Planned movement: Larito marks it as realized on its date. Absent: on creation, true for an automatic debit method;
    /// on an edit, keeps the current value.
    /// </summary>
    public bool? AutoRealize { get; set; }

    /// <summary>ID-only reference to an Asset in the Assets module.</summary>
    public Guid? AssetId { get; set; }

    /// <summary>How this movement relates to the linked Asset (1=Contribution, 2=Acquisition, 3=LoanDisbursement, 4=DebtPayment, 5=Expense).</summary>
    public int? AssetRole { get; set; }

    /// <summary>ID-only reference to a Goal in the Goals module.</summary>
    public Guid? GoalId { get; set; }
}

/// <summary><c>kind</c>: <c>promotion</c> | <c>coupon</c> | <c>store_balance</c> | <c>cashback</c>.</summary>
public record MovementDiscountInput(decimal Value, string Kind, DateOnly? ExpectedAt = null, string? Destination = null);

/// <summary><paramref name="Kind"/>: <c>cashback</c> | <c>refund</c> | <c>return</c> | <c>other</c>.</summary>
public record MovementCardCreditInput(string Kind, Guid? OriginalPurchaseId = null);

public record MovementLineInput(Guid SubCategoryId, decimal Value, string? Description = null);

public record MovementInvoiceInput(int Year, int Month);

public record MovementInstallmentInput(int Number, int Total, Guid? GroupId = null);

/// <summary>One line of the bank's installment plan.</summary>
public record MovementInstallmentRowInput(int Number, DateTime Date, decimal Value, MovementInvoiceInput? Invoice = null);

/// <summary>A card purchase in installments; <paramref name="Plan"/> only when the bank's dates or values differ.</summary>
public record MovementInstallmentsInput(int Count, List<MovementInstallmentRowInput>? Plan = null,
    List<MovementInstallmentInvoiceInput>? Invoices = null);

/// <summary>The card invoice the person chose for one installment.</summary>
public record MovementInstallmentInvoiceInput(int Number, int Year, int Month);

public record RegisterFinancialMovementInput : MovementFieldsInput
{
    /// <summary>From "Importar de PDF": the file becomes the attachment and the origin is <c>pdf_import_ai</c>.</summary>
    public Guid? DraftId { get; init; }

    /// <summary>
    /// With <see cref="DraftId"/>: where the person put the file, <c>invoice</c> or <c>receipt</c>; absent = what the
    /// document read suggests.
    /// </summary>
    public string? DraftAttachmentKind { get; init; }

    /// <summary>Card cash advance only: its fee, created as a second movement (an expense in "Bank fees").</summary>
    public MovementFeeInput? Fee { get; init; }

    /// <summary>"Lançar taxa": the card cash advance this expense is the fee of.</summary>
    public Guid? ParentMovementId { get; init; }

    /// <summary>Creates the whole series of a card purchase in installments (the value is the total).</summary>
    public MovementInstallmentsInput? Installments { get; init; }

    /// <summary>
    /// A purchase paid with 2 or 3 different methods (the value is the total): one payment each, in this order; the last
    /// takes what is left. Only a realized one-off expense with one category, with no installments. The movement's own
    /// <c>paymentMethodId</c> is the first payment's.
    /// </summary>
    public List<MovementPaymentInput>? Payments { get; init; }
}

public record MovementFeeInput(decimal Value);

/// <summary>Calendar repetition rule input (<c>unit</c>: <c>week</c> | <c>month</c> | <c>year</c>; <c>monthBy</c>: <c>day</c> | <c>weekday</c>).</summary>
public record MovementRepeatInput(
    string Unit,
    int Every = 1,
    List<int>? Weekdays = null,
    string? MonthBy = "day",
    DateOnly? EndDate = null,
    int? Count = null);

/// <summary>
/// One payment of a purchase paid with more than one method; the last one may leave the value out (it takes the rest). A credit
/// card payment may state its <c>Installments</c> (a count, and the bank's dates and values when they are not equal parts) and
/// the <c>Invoice</c> it goes to.
/// </summary>
public record MovementPaymentInput(Guid PaymentMethodId, decimal? Value = null, MovementInstallmentsInput? Installments = null,
    MovementInvoiceInput? Invoice = null);
