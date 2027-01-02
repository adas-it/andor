using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Domain;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.FinancialMovements;

/// <summary>How a financial movement relates to an Asset in the Assets service.</summary>
public enum AssetMovementRole
{
    /// <summary>Investment contribution or withdrawal (adjusts investment balance since ValueDate).</summary>
    Contribution = 1,

    /// <summary>Purchase / acquisition cost of a physical asset (history only; does not alter market value).</summary>
    Acquisition = 2,

    /// <summary>Loan / credit disbursement received for the asset (history only; does not alter market value).</summary>
    LoanDisbursement = 3,

    /// <summary>Loan installment or amortization payment (reduces effective debt balance since ValueDate).</summary>
    DebtPayment = 4,

    /// <summary>Maintenance, tax, insurance, or operating expense (counts toward annual asset expenses).</summary>
    Expense = 5,
}

/// <summary>What a movement is made of, as entered in the dialog (or the import).</summary>
public sealed record MovementDetails(
    DateTime Date,
    string? Name,
    string? Description,
    decimal Value,
    PaymentMethod PaymentMethod,
    MovementStatus? Status,
    SubCategory? SubCategory = null,
    IReadOnlyList<MovementLineValues>? Lines = null,
    /// <summary>
    /// Only needed without subcategory/lines; an invoice payment is always an expense. <see cref="MovementType.Transfer"/>
    /// makes a transfer (with <see cref="TransferKind"/>).
    /// </summary>
    MovementType? Type = null,
    /// <summary>Credit purchase or cash advance (computed from the closing day when null), or the month an invoice payment pays.</summary>
    InvoicePeriod.Invoice? Invoice = null,
    /// <summary>The card an invoice payment pays.</summary>
    PaymentMethod? InvoiceCard = null,
    MovementInstallment? Installment = null,
    Guid? RecurrenceId = null,
    TransferKind? TransferKind = null,
    MovementDiscount? Discount = null,
    /// <summary>Links the movements of one payslip. Taken when the movement is created; an edit never changes it.</summary>
    Guid? PayslipId = null,
    /// <summary>A card cash advance whose debt is paid by installments, so it is on no invoice. Taken on creation.</summary>
    bool RepaidInInstallments = false,
    /// <summary>An installment of an advance: how much of the advance it gives back. Taken on creation.</summary>
    decimal? Principal = null,
    /// <summary>
    /// Planned movement only: the system marks it realized on its date (Larito). Null: on creation, true for an automatic
    /// debit method; on an edit, keeps the movement's own.
    /// </summary>
    bool? AutoRealize = null,
    /// <summary>
    /// Card only: the person chose this invoice. Null: on creation, when it is not the one the date gives; on an edit, kept
    /// while the invoice stays the same.
    /// </summary>
    bool? InvoiceIsManual = null,
    /// <summary>A credit on a card invoice. Taken on creation; an edit without it keeps the movement's own.</summary>
    CardCredit? CardCredit = null,
    /// <summary>ID-only link to an Asset in the Assets service.</summary>
    Guid? AssetId = null,
    /// <summary>How the movement relates to the linked Asset.</summary>
    AssetMovementRole? AssetRole = null,
    /// <summary>ID-only link to a Goal in the Goals service.</summary>
    Guid? GoalId = null,
    /// <summary>ID-only link to a PlanningTask in the Tasks service.</summary>
    Guid? PlanningTaskId = null,
    /// <summary>Date of the recurrence rule that this movement fulfils; null keeps existing or falls back to the movement date.</summary>
    DateOnly? RecurrenceDate = null);

/// <summary>
/// An income or expense of an account. Simple (one subcategory) or split in lines; a credit card purchase lands in an
/// invoice and does not leave the balance; an invoice payment leaves the balance and has no category. A transfer (card
/// cash advance) is neither: it enters the balance and the card's invoice, with no category.
/// </summary>
public class FinancialMovement : Entity<FinancialMovementId>, ISoftDeletableEntity
{
    public const int NameMaxLength = 120;
    public const int MinLines = 2;
    public const int MaxLines = 20;
    public const int TrashDays = 30;

    public DateTime Date { get; private set; }

    /// <summary>As it appears on the statement. Stored as typed; upper case is a display concern.</summary>
    public string Name { get; private set; } = string.Empty;

    public string? Description { get; private set; }

    /// <summary>Simple movement: its subcategory. Null when split or an invoice payment.</summary>
    public SubCategoryId? SubCategoryId { get; private set; }

    public SubCategory? SubCategory { get; private set; }

    public IReadOnlyCollection<FinancialMovementLine> Lines => [.. _lines];
    private readonly List<FinancialMovementLine> _lines = [];

    public MovementType Type { get; private set; } = MovementType.Undefined;

    public MovementStatus Status { get; private set; }

    public PaymentMethodId PaymentMethodId { get; private set; }

    public PaymentMethod? PaymentMethod { get; private set; }

    /// <summary>The payment method; throws when the movement was loaded without it.</summary>
    public PaymentMethod RequiredPaymentMethod => PaymentMethod ?? throw new InvalidOperationException("The movement was loaded without its payment method.");

    /// <summary>Invoice payment: the card being paid. (A credit purchase's card is its payment method.)</summary>
    public PaymentMethodId? InvoiceCardId { get; private set; }

    public int? InvoiceYear { get; private set; }

    public int? InvoiceMonth { get; private set; }

    /// <summary>A card movement whose invoice the person chose: a change of the card's closing day does not move it.</summary>
    public bool InvoiceIsManual { get; private set; }

    public int? InstallmentNumber { get; private set; }

    public int? InstallmentTotal { get; private set; }

    public Guid? InstallmentGroupId { get; private set; }

    public MovementInstallment? Installment
    {
        get => InstallmentNumber is { } number && InstallmentTotal is { } total && InstallmentGroupId is { } group
            ? new MovementInstallment(number, total, group)
            : null;
        private set => (InstallmentNumber, InstallmentTotal, InstallmentGroupId) = (value?.Number, value?.Total, value?.GroupId);
    }

    public Guid? RecurrenceId { get; private set; }

    /// <summary>Date of the recurrence rule that this movement fulfils; null on old rows means <c>DateOnly.FromDateTime(Date)</c>.</summary>
    public DateOnly? RecurrenceDate { get; private set; }

    public DateOnly EffectiveRecurrenceDate => RecurrenceDate ?? DateOnly.FromDateTime(Date);

    /// <summary>ID-only reference to an Asset in the Assets module.</summary>
    public Guid? AssetId { get; private set; }

    /// <summary>How this movement relates to the linked Asset.</summary>
    public AssetMovementRole? AssetRole { get; private set; }

    /// <summary>ID-only reference to a Goal in the Goals module.</summary>
    public Guid? GoalId { get; private set; }

    /// <summary>ID-only reference to a PlanningTask in the Tasks module.</summary>
    public Guid? PlanningTaskId { get; private set; }

    public void LinkToAsset(Guid assetId, AssetMovementRole role)
    {
        AssetId = assetId;
        AssetRole = role;
    }

    public void ClearAssetId()
    {
        AssetId = null;
        AssetRole = null;
    }

    public void ClearGoalId() => GoalId = null;

    public void SetPlanningTaskId(Guid? planningTaskId) => PlanningTaskId = planningTaskId;

    /// <summary>The payslip this movement is a line of (gross income or deduction).</summary>
    public Guid? PayslipId { get; private set; }

    public decimal? DiscountValue { get; private set; }

    public DiscountKind? DiscountKind { get; private set; }

    public DateOnly? DiscountExpectedAt { get; private set; }

    public MovementDiscount? Discount
    {
        get => DiscountValue is { } value && DiscountKind is { } kind
            ? new MovementDiscount(value, kind, DiscountExpectedAt, CashbackOnInvoice)
            : null;
        private set => (DiscountValue, DiscountKind, DiscountExpectedAt, CashbackOnInvoice) =
            (value?.Value, value?.Kind, value?.ExpectedAt, value?.OnInvoice ?? false);
    }

    /// <summary>The cashback comes back as a credit on the card invoice, not as money in the balance.</summary>
    public bool CashbackOnInvoice { get; private set; }

    public CardCreditKind? CardCreditKind { get; private set; }

    /// <summary>The purchase a card credit refers to, when the person pointed at one.</summary>
    public Guid? OriginalPurchaseId { get; private set; }

    /// <summary>A card credit with an expense category: it takes its value off that spending.</summary>
    public bool OffsetsExpense { get; private set; }

    /// <summary>Money coming back that counts as negative spending: a cashback arriving or a card credit on an expense.</summary>
    public bool ReducesSpending => IsCashbackCredit || OffsetsExpense;

    public CardCredit? CardCredit => CardCreditKind is { } kind ? new CardCredit(kind, OriginalPurchaseId) : null;

    /// <summary>The price before the discount ("on the receipt"); null without one.</summary>
    public decimal? GrossValue => Discount is { Kind: not FinancialMovements.DiscountKind.Cashback } discount ? Value + discount.Value : null;

    /// <summary>The discount when it is a cashback: money that comes back, not a lower price.</summary>
    public MovementDiscount? Cashback => Discount is { Kind: FinancialMovements.DiscountKind.Cashback } discount ? discount : null;

    /// <summary>
    /// The money of a cashback arriving: it enters the balance as a deposit, but it is not income. In income, expenses and
    /// categories it counts as negative spending (<see cref="ResultType"/>, <see cref="ResultValue"/>).
    /// </summary>
    public bool IsCashbackCredit { get; private set; }

    public MovementType ResultType => ReducesSpending ? MovementType.MoneySpending : Type;

    /// <summary>What counts as spending or income: of an installment of an advance, only what is above the part repaid.</summary>
    public decimal ResultValue => ReducesSpending ? -Value : Value - (PrincipalValue ?? 0);

    /// <summary>A card cash advance repaid in installments: its money is in the balance and its debt in those.</summary>
    public bool IsRepaidInInstallments { get; private set; }

    /// <summary>An installment of an advance: the part of the amount advanced that it gives back.</summary>
    public decimal? PrincipalValue { get; private set; }

    public bool IsAdvanceRepayment => PrincipalValue is not null;

    /// <summary>
    /// Planned and set to be realized by itself on its date (the daily job, as "Assistente Pessoal: Larito"). The default is
    /// true for an automatic debit method; for the others, the person is reminded to schedule it.
    /// </summary>
    public bool AutoRealize { get; private set; }

    /// <summary>True when the daily job must realize it: planned, set to realize itself and its day has come.</summary>
    public bool IsDueForAutoRealize(DateOnly today)
        => !IsDeleted && AutoRealize && Status == MovementStatus.Expected && !IsTransfer && DateOnly.FromDateTime(Date) <= today;

    /// <summary>The spreadsheet import that created it (<c>Origin = SpreadsheetImport</c>).</summary>
    public Guid? ImportBatchId { get; private set; }

    public void MarkImported(Guid batchId) => ImportBatchId = batchId;

    public MovementOrigin Origin { get; private set; } = MovementOrigin.Manual;

    /// <summary>The imported file name, when there is one.</summary>
    public string? OriginDetail { get; private set; }

    public AccountId AccountId { get; private set; }

    public Account? Account { get; private set; }

    public decimal Value { get; private set; }

    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public Guid? DeletedByUserId { get; private set; }
    public DateTime? DeletedAt { get; private set; }

    public bool IsDeleted { get; private set; }

    /// <summary>Transfers only (set on creation, never changed).</summary>
    public TransferKind? TransferKind { get; private set; }

    /// <summary>
    /// The movement this one belongs to: the fee of a card cash advance points to the advance. Deleting or restoring
    /// the parent does the same to its children.
    /// </summary>
    public FinancialMovementId? ParentMovementId { get; private set; }

    public bool IsTransfer => Type == MovementType.Transfer;

    public bool IsCardCashAdvance => IsTransfer && TransferKind == FinancialMovements.TransferKind.CardCashAdvance;

    public bool IsInvestmentTransfer => IsTransfer && TransferKind.IsInvestment();

    public decimal SignedBalanceValue => TransferKindExtensions.SignedBalanceDelta(Type, TransferKind, Value);

    /// <summary>The fee of a card cash advance: an expense whose parent is the advance.</summary>
    public bool IsAdvanceFee => ParentMovementId is not null && !IsCashbackCredit && !IsAdvanceRepayment && SplitPayments is null;

    /// <summary>
    /// A purchase paid with more than one method: how many payments it has, on each of its movements. The first one is the
    /// purchase (it holds the others as children); the rest follow it (delete, restore) and are shown inside it.
    /// </summary>
    public int? SplitPayments { get; private set; }

    public bool IsMultiPayment => SplitPayments is not null;

    /// <summary>One of the payments after the first of a split purchase.</summary>
    public bool IsExtraPayment => SplitPayments is not null && ParentMovementId is not null;

    /// <summary>Paid with a credit card, so it lands in an invoice: a card purchase or a card cash advance.</summary>
    public bool IsOnCardInvoice => PaymentMethod?.Kind == PaymentMethodKind.Credit && !IsRepaidInInstallments;

    /// <summary>A purchase with a credit card (not a cash advance, which is a transfer).</summary>
    public bool IsCreditPurchase => IsOnCardInvoice && !IsTransfer;

    public bool IsInvoicePayment => PaymentMethod?.Kind == PaymentMethodKind.InvoicePayment;

    /// <summary>A card purchase does not leave the balance (its invoice payment does); a cash advance enters it.</summary>
    public bool AffectsBalance => !IsCreditPurchase;

    /// <inheritdoc cref="MovementResult"/>
    public bool CountsInResult => MovementResult.Counts(Type, PaymentMethod?.Kind);

    /// <summary>The categories follow <see cref="CountsInResult"/>: no invoice payment (its purchases already count), no transfer.</summary>
    public bool CountsInCategories => CountsInResult;

    public bool IsSplit => _lines.Count > 0;

    /// <summary>The last edit was made by someone other than the creator.</summary>
    public bool EditedByOther => UpdatedByUserId is { } editor && editor != CreatedByUserId;

    public DateTime? PurgeAt => DeletedAt?.AddDays(TrashDays);

    /// <summary>
    /// What the movement adds to each subcategory in the category reports: the lines of a split movement, the single
    /// subcategory otherwise, nothing when it does not count in the result (<see cref="CountsInResult"/>).
    /// </summary>
    public IEnumerable<(SubCategory SubCategory, decimal Value)> CategoryParts()
    {
        if (!CountsInResult)
        {
            yield break;
        }

        if (_lines.Count > 0)
        {
            foreach (var line in _lines)
            {
                yield return (line.SubCategory, line.Value);
            }

            yield break;
        }

        if (SubCategory != null)
        {
            yield return (SubCategory, ResultValue);
        }
    }

    protected FinancialMovement()
    {
        Id = FinancialMovementId.New();
        Description = string.Empty;
        Status = MovementStatus.Undefined;
    }

    /// <summary>Creates a movement authored by <paramref name="userId"/>.</summary>
    public static (DomainResult, FinancialMovement?) Create(
        FinancialMovementId id,
        MovementDetails details,
        Account account,
        Guid userId,
        DateTime utcNow,
        MovementOrigin origin = MovementOrigin.Manual,
        string? originDetail = null)
    {
        var entity = new FinancialMovement
        {
            Id = id,
            Account = account,
            AccountId = account.Id,
            CreatedByUserId = userId,
            CreatedAt = utcNow,
            Origin = origin,
            OriginDetail = string.IsNullOrWhiteSpace(originDetail) ? null : originDetail.Trim()[..Math.Min(originDetail.Trim().Length, 260)],
        };
        entity.PayslipId = details.PayslipId;
        entity.IsRepaidInInstallments = details.RepaidInInstallments && details.Type == MovementType.Transfer;
        entity.PrincipalValue = details.Principal;
        entity.AutoRealize = details.AutoRealize ?? details.PaymentMethod?.Kind == PaymentMethodKind.AutomaticDebit;
        entity.Apply(details, utcNow);
        entity.TransferKind = entity.IsTransfer ? details.TransferKind : null;
        entity.ValidateTransferDate(utcNow);
        var result = entity.Validate();

        return result.IsFailure ? (result, null) : (result, entity);
    }

    /// <summary>The credit of a purchase's cashback (see <see cref="CashbackCreditDetails"/>).</summary>
    public static (DomainResult, FinancialMovement?) CreateCashbackCredit(FinancialMovementId id, FinancialMovement purchase,
        MovementDetails details, Account account, Guid userId, DateTime utcNow)
    {
        var entity = new FinancialMovement
        {
            Id = id,
            Account = account,
            AccountId = account.Id,
            CreatedByUserId = userId,
            CreatedAt = utcNow,
            Origin = MovementOrigin.System,
            IsCashbackCredit = true,
        };
        entity.AttachTo(purchase);
        entity.Apply(details, utcNow);
        var result = entity.Validate();

        return result.IsFailure ? (result, null) : (result, entity);
    }

    /// <summary>
    /// What the credit of this purchase's cashback is: same name and subcategory (of the largest line on a split), on the
    /// arrival day. Planned until confirmed; born realized when the day has come and the purchase is realized. A credit
    /// already confirmed stays so, unless its day moves to the future.
    /// </summary>
    public MovementDetails CashbackCreditDetails(PaymentMethod method, DateOnly expectedAt, FinancialMovement? current, DateTime utcNow)
    {
        var arrived = expectedAt <= DateOnly.FromDateTime(utcNow);
        var realized = arrived && (current is null ? Status == MovementStatus.Accomplished : current.Status == MovementStatus.Accomplished);
        var sub = SubCategory ?? _lines.OrderByDescending(x => x.Value).Select(x => x.SubCategory).FirstOrDefault();

        return new MovementDetails(expectedAt.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc), Name, null, Cashback!.Value, method,
            realized ? MovementStatus.Accomplished : MovementStatus.Expected, sub);
    }

    /// <summary>Whether saving <paramref name="details"/> would change nothing.</summary>
    public bool Matches(MovementDetails details)
        => Date == details.Date && Name == details.Name && Value == details.Value && PaymentMethodId == details.PaymentMethod.Id &&
           Status == details.Status && SubCategoryId == details.SubCategory?.Id;

    /// <summary>
    /// Replaces the movement's fields, keeping its identity and origin. Fields stay as they were when invalid. The type
    /// and the transfer kind do not change: a transfer stays a transfer of the same kind, and nothing becomes one.
    /// </summary>
    public DomainResult Update(MovementDetails details, Guid userId, DateTime utcNow)
    {
        if (IsTransfer != (details.Type == MovementType.Transfer) || (IsTransfer && details.TransferKind != TransferKind))
        {
            AddNotification(nameof(Type), FinancialMovementErrorMessages.TransferTypeImmutable, FinancialMovementErrorCode.TransferTypeImmutable);
            return Validate();
        }

        if (IsMultiPayment)
        {
            AddNotification(nameof(Value), FinancialMovementErrorMessages.SplitPaymentIsFixed, FinancialMovementErrorCode.SplitPaymentIsFixed);
            return Validate();
        }

        if (details.CardCredit is not null && CardCreditKind is null)
        {
            AddNotification(nameof(CardCredit), FinancialMovementErrorMessages.InvalidCardCredit, FinancialMovementErrorCode.InvalidCardCredit);
            return Validate();
        }

        // the installments were made from this card; the amount can change, and they are shared out again over it
        if (IsRepaidInInstallments && details.PaymentMethod.Id != PaymentMethodId)
        {
            AddNotification(nameof(Value), FinancialMovementErrorMessages.AdvanceInInstallmentsIsFixed,
                FinancialMovementErrorCode.AdvanceInInstallmentsIsFixed);
            return Validate();
        }

        var snapshot = Snapshot();
        if (IsAdvanceRepayment && details.Principal is { } principal)
        {
            PrincipalValue = principal;
        }

        Apply(details, utcNow);
        ValidateTransferDate(utcNow);
        var result = Validate();
        if (result.IsFailure)
        {
            Restore(snapshot);
            return result;
        }

        UpdatedByUserId = userId;
        UpdatedAt = utcNow;
        return result;
    }

    /// <summary>Marks the status as realized (e.g. a receipt was attached). False when it already was.</summary>
    public bool MarkRealized(Guid? userId, DateTime utcNow)
    {
        if (Status == MovementStatus.Accomplished)
        {
            return false;
        }

        Status = MovementStatus.Accomplished;
        UpdatedAt = utcNow;
        if (userId is { } user)
        {
            UpdatedByUserId = user;
        }

        return true;
    }

    /// <summary>Moves the movement to the trash (soft delete, restorable for <see cref="TrashDays"/> days).</summary>
    public DomainResult Delete(Guid userId, DateTime utcNow)
    {
        IsDeleted = true;
        DeletedByUserId = userId;
        DeletedAt = utcNow;
        return DomainResult.Success();
    }

    public DomainResult SoftDelete()
    {
        IsDeleted = true;
        DeletedAt ??= DateTime.UtcNow;
        return DomainResult.Success();
    }

    /// <summary>
    /// Gone for good: past the trash window, so it is no longer listed nor restorable and the purge job removes it with its
    /// lines, history and files.
    /// </summary>
    public void Discard(Guid userId, DateTime utcNow)
    {
        IsDeleted = true;
        DeletedByUserId = userId;
        DeletedAt = utcNow.AddDays(-(TrashDays + 1));
    }

    /// <summary>In the trash and still restorable.</summary>
    public bool IsInTrash(DateTime utcNow) => IsDeleted && !(DeletedAt is { } deletedAt && deletedAt.AddDays(TrashDays) < utcNow);

    /// <summary>Takes the movement out of the trash, within <see cref="TrashDays"/> days.</summary>
    public DomainResult RestoreFromTrash(Guid userId, DateTime utcNow)
    {
        if (!IsDeleted)
        {
            AddNotification(nameof(IsDeleted), FinancialMovementErrorMessages.NotDeleted, FinancialMovementErrorCode.NotDeleted);
            return Validate();
        }

        if (DeletedAt is { } deletedAt && deletedAt.AddDays(TrashDays) < utcNow)
        {
            AddNotification(nameof(DeletedAt), FinancialMovementErrorMessages.RestoreWindowOver, FinancialMovementErrorCode.RestoreWindowOver);
            return Validate();
        }

        IsDeleted = false;
        DeletedAt = null;
        DeletedByUserId = null;
        UpdatedByUserId = userId;
        UpdatedAt = utcNow;
        return DomainResult.Success();
    }

    public DomainResult Restore()
    {
        IsDeleted = false;
        DeletedAt = null;
        DeletedByUserId = null;
        return DomainResult.Success();
    }

    /// <summary>Makes this movement a child of <paramref name="parent"/> (the fee of a card cash advance).</summary>
    public void AttachTo(FinancialMovement parent) => ParentMovementId = parent.Id;

    /// <summary>Marks this movement as one of <paramref name="payments"/> payments of the same purchase.</summary>
    public void MarkSplit(int payments) => SplitPayments = payments;

    /// <summary>
    /// A payment of a split purchase that stays when the purchase is edited: it takes what the new version of that payment has.
    /// The purchase is edited as a whole, so this skips the rules of a single movement (which refuse the edit of one payment).
    /// </summary>
    public void TakeSplitPartFrom(FinancialMovement part, Guid userId, DateTime utcNow)
    {
        Date = part.Date;
        Name = part.Name;
        Description = part.Description;
        Value = part.Value;
        PaymentMethod = part.PaymentMethod;
        PaymentMethodId = part.PaymentMethodId;
        SubCategory = part.SubCategory;
        SubCategoryId = part.SubCategoryId;
        Type = part.Type;
        Status = part.Status;
        InvoiceYear = part.InvoiceYear;
        InvoiceMonth = part.InvoiceMonth;
        InvoiceIsManual = part.InvoiceIsManual;
        Installment = part.Installment;
        Discount = part.Discount;
        AutoRealize = part.AutoRealize;
        SplitPayments = part.SplitPayments;
        _lines.Clear();
        _lines.AddRange(part._lines.Select((line, index) =>
            FinancialMovementLine.New(Id, new MovementLineValues(line.SubCategory, line.Value, line.Description), index + 1)));
        UpdatedByUserId = userId;
        UpdatedAt = utcNow;
    }

    /// <summary>The installments of a payment that stays in an edited purchase keep the group they had.</summary>
    public void KeepInstallmentGroup(Guid groupId)
    {
        if (Installment is { } installment)
        {
            Installment = installment with { GroupId = groupId };
        }
    }

    /// <summary>
    /// A card cash advance already recorded will be repaid in installments: from now on the card invoices get the
    /// installments instead of the advance, and its amount and card stay fixed.
    /// </summary>
    public DomainResult RepayInInstallments()
    {
        if (!IsCardCashAdvance || IsRepaidInInstallments || IsDeleted || Installment is not null)
        {
            AddNotification(nameof(Installment), FinancialMovementErrorMessages.InvalidInstallment, FinancialMovementErrorCode.InvalidInstallment);
            return Validate();
        }

        IsRepaidInInstallments = true;
        return DomainResult.Success();
    }

    /// <summary>A transfer is always realized: it cannot be dated after today.</summary>
    private void ValidateTransferDate(DateTime utcNow)
    {
        if (IsTransfer && DateOnly.FromDateTime(Date) > DateOnly.FromDateTime(utcNow))
        {
            AddNotification(nameof(Date), FinancialMovementErrorMessages.TransferDateInFuture, FinancialMovementErrorCode.TransferDateInFuture);
        }
    }

    private void Apply(MovementDetails details, DateTime utcNow)
    {
        var previousDate = Date;
        var previousRecurrenceId = RecurrenceId;
        var previousRecurrenceDate = RecurrenceDate;

        Date = details.Date;
        Name = (details.Name ?? string.Empty).Trim();
        Description = string.IsNullOrWhiteSpace(details.Description) ? null : details.Description.Trim();
        Value = details.Value;
        PaymentMethod = details.PaymentMethod;
        PaymentMethodId = details.PaymentMethod?.Id ?? PaymentMethodId;
        Installment = details.Installment;
        RecurrenceId = details.RecurrenceId;
        if (details.RecurrenceId is null)
        {
            RecurrenceDate = null;
        }
        else if (details.RecurrenceDate is { } explicitRecurrenceDate)
        {
            RecurrenceDate = explicitRecurrenceDate;
        }
        else if (previousRecurrenceId == details.RecurrenceId)
        {
            RecurrenceDate = previousRecurrenceDate ?? DateOnly.FromDateTime(previousDate);
        }
        else
        {
            RecurrenceDate = DateOnly.FromDateTime(details.Date);
        }
        AssetId = details.AssetId;
        AssetRole = details.AssetId is not null ? details.AssetRole : null;
        GoalId = details.GoalId;
        if (details.PlanningTaskId is not null)
        {
            PlanningTaskId = details.PlanningTaskId;
        }
        Discount = details.Discount;
        if (details.AutoRealize is { } autoRealize)
        {
            AutoRealize = autoRealize;
        }

        if (details.CardCredit is { } credit)
        {
            (CardCreditKind, OriginalPurchaseId) = (credit.Kind, credit.OriginalPurchaseId);
        }

        ApplyClassification(details);
        ApplyInvoice(details);
        Status = StatusFor(details, utcNow);

        if (IsInvoicePayment && details.InvoiceCard is { Kind: not PaymentMethodKind.Credit })
        {
            InvoiceCardId = null;
        }
    }

    /// <summary>One subcategory or lines, and the type that follows from them.</summary>
    private void ApplyClassification(MovementDetails details)
    {
        _lines.Clear();
        if (details.Lines is { Count: > 0 } lines)
        {
            SubCategory = null;
            SubCategoryId = null;
            _lines.AddRange(lines.Select((line, index) => FinancialMovementLine.New(Id, line, index + 1)));
        }
        else
        {
            SubCategory = details.SubCategory;
            SubCategoryId = details.SubCategory?.Id;
        }

        OffsetsExpense = CardCreditKind is not null && SubCategory?.Type == MovementType.MoneySpending;
        if (IsCashbackCredit || CardCreditKind is not null)
        {
            Type = MovementType.MoneyDeposit;
        }
        else if (details.Type == MovementType.Transfer)
        {
            Type = MovementType.Transfer;
        }
        else
        {
            Type = IsInvoicePayment
                ? MovementType.MoneySpending
                : details.SubCategory?.Type ?? details.Lines?.FirstOrDefault()?.SubCategory.Type ?? details.Type ?? MovementType.Undefined;
        }
    }

    private void ApplyInvoice(MovementDetails details)
    {
        var (previousYear, previousMonth, wasManual) = (InvoiceYear, InvoiceMonth, InvoiceIsManual);
        InvoiceIsManual = false;
        InvoiceCardId = null;
        InvoiceYear = null;
        InvoiceMonth = null;
        if (IsOnCardInvoice && details.PaymentMethod.ClosingDay is { } closing)
        {
            var computed = InvoicePeriod.ForPurchase(details.Date, closing);
            var invoice = details.Invoice ?? computed;
            InvoiceYear = invoice.Year;
            InvoiceMonth = invoice.Month;
            var unchanged = previousYear == invoice.Year && previousMonth == invoice.Month;
            InvoiceIsManual = details.InvoiceIsManual ?? (unchanged ? wasManual : details.Invoice is not null && invoice != computed);
        }
        else if (IsInvoicePayment && details.Invoice is { } paid)
        {
            InvoiceCardId = details.InvoiceCard?.Id;
            InvoiceYear = paid.Year;
            InvoiceMonth = paid.Month;
        }
    }

    private MovementStatus StatusFor(MovementDetails details, DateTime utcNow)
    {
        // A transfer is always realized (its date cannot be in the future).
        if (IsTransfer)
        {
            return MovementStatus.Accomplished;
        }

        // A card purchase is realized once its date arrives; only recurrences/imports create future ones.
        if (IsCreditPurchase)
        {
            return DateOnly.FromDateTime(details.Date) <= DateOnly.FromDateTime(utcNow) ? MovementStatus.Accomplished : MovementStatus.Expected;
        }

        return details.Status ?? MovementStatus.Expected;
    }

    private object Snapshot()
        => (Date, Name, Description, Value, PaymentMethod, PaymentMethodId, SubCategory, SubCategoryId, Type, Status,
            InvoiceCardId, InvoiceYear, InvoiceMonth, Installment, (RecurrenceId, RecurrenceDate), _lines.ToList(), Discount, AutoRealize, PrincipalValue,
            InvoiceIsManual, (CardCreditKind, OriginalPurchaseId, OffsetsExpense), (AssetId, AssetRole, GoalId, PlanningTaskId));

    private void Restore(object snapshot)
    {
        var s = ((DateTime, string, string?, decimal, PaymentMethod, PaymentMethodId, SubCategory?, SubCategoryId?, MovementType,
            MovementStatus, PaymentMethodId?, int?, int?, MovementInstallment?, (Guid?, DateOnly?), List<FinancialMovementLine>,
            MovementDiscount?, bool, decimal?, bool, (CardCreditKind?, Guid?, bool), (Guid?, AssetMovementRole?, Guid?, Guid?)))snapshot;
        (Date, Name, Description, Value, PaymentMethod, PaymentMethodId, SubCategory, SubCategoryId, Type, Status,
            InvoiceCardId, InvoiceYear, InvoiceMonth, Installment, (RecurrenceId, RecurrenceDate), _, Discount, AutoRealize, PrincipalValue,
            InvoiceIsManual, (CardCreditKind, OriginalPurchaseId, OffsetsExpense), (AssetId, AssetRole, GoalId, PlanningTaskId)) = s;
        _lines.Clear();
        _lines.AddRange(s.Item16);
    }

    protected override DomainResult Validate()
    {
        AddNotification(PaymentMethod.NotNull());
        AddNotification(Account.NotNull());

        if (string.IsNullOrWhiteSpace(Name) || Name.Length > NameMaxLength)
        {
            AddNotification(nameof(Name), FinancialMovementErrorMessages.NameRequired, FinancialMovementErrorCode.NameRequired);
        }

        ValidateValueAndDate();

        if (IsTransfer)
        {
            ValidateTransfer();
        }
        else if (IsInvoicePayment)
        {
            ValidateInvoicePayment();
        }
        else
        {
            ValidateCategoryOrLines();
        }

        if (IsOnCardInvoice && (InvoiceYear is null || InvoiceMonth is not (>= 1 and <= 12)))
        {
            AddNotification(nameof(InvoiceMonth), FinancialMovementErrorMessages.InvoiceRequired, FinancialMovementErrorCode.InvoiceRequired);
        }

        if (Installment is { } installment && (installment.Total is < Accounts.InstallmentPurchase.MinCount or > Accounts.InstallmentPurchase.MaxCount || installment.Number < 1 || installment.Number > installment.Total))
        {
            AddNotification(nameof(Installment), FinancialMovementErrorMessages.InvalidInstallment, FinancialMovementErrorCode.InvalidInstallment);
        }

        if (PrincipalValue is { } principal && (!IsOnCardInvoice || Type != MovementType.MoneySpending || IsSplit || Value < principal))
        {
            AddNotification(nameof(PrincipalValue), FinancialMovementErrorMessages.InvalidInstallment, FinancialMovementErrorCode.InvalidInstallment);
        }

        ValidateDiscount();
        ValidateCardCredit();

        if (IsCashbackCredit && RecurrenceId is not null)
        {
            AddNotification(nameof(RecurrenceId), FinancialMovementErrorMessages.RepeatRuleInvalid, FinancialMovementErrorCode.RepeatRuleInvalid);
        }

        return base.Validate();
    }

    /// <summary>A card credit is one value with one category on a credit card: no lines, discount, installments or repeat.</summary>
    private void ValidateCardCredit()
    {
        if (CardCreditKind is not { } kind)
        {
            return;
        }

        if (!Enum.IsDefined(kind) || !IsCreditPurchase || SubCategory is null || IsSplit || Discount is not null ||
            Installment is not null || RecurrenceId is not null)
        {
            AddNotification(nameof(CardCredit), FinancialMovementErrorMessages.InvalidCardCredit, FinancialMovementErrorCode.InvalidCardCredit);
        }
    }

    /// <summary>Only a purchase has a discount: not income, a transfer or an invoice payment.</summary>
    private void ValidateDiscount()
    {
        if (Discount is not { } discount)
        {
            return;
        }

        if (Type != MovementType.MoneySpending || IsInvoicePayment)
        {
            AddNotification(nameof(Discount), FinancialMovementErrorMessages.DiscountOnlyOnExpense, FinancialMovementErrorCode.DiscountOnlyOnExpense);
        }

        if (discount.Value <= 0 || decimal.Round(discount.Value, 2) != discount.Value || !Enum.IsDefined(discount.Kind) ||
            !ArrivalIsValid(discount) || !DestinationIsValid(discount))
        {
            AddNotification(nameof(Discount), FinancialMovementErrorMessages.InvalidDiscount, FinancialMovementErrorCode.InvalidDiscount);
        }
    }

    /// <summary>
    /// Only a cashback has an arrival day: required, not before the purchase. It cannot give back more than was paid.
    /// </summary>
    private bool ArrivalIsValid(MovementDiscount discount)
        => discount.Kind == FinancialMovements.DiscountKind.Cashback
            ? discount.ExpectedAt is { } day && day >= DateOnly.FromDateTime(Date) &&
              // on the first of the installments it is the cashback of the whole purchase
              (discount.Value <= Value || Installment is not null)
            : discount.ExpectedAt is null;

    /// <summary>Only the cashback of a card purchase can go to the invoice.</summary>
    private bool DestinationIsValid(MovementDiscount discount)
        => !discount.OnInvoice || (discount.Kind == FinancialMovements.DiscountKind.Cashback && IsCreditPurchase);

    private void ValidateValueAndDate()
    {
        if (Value <= 0 || decimal.Round(Value, 2) != Value)
        {
            AddNotification(nameof(Value),
                FinancialMovementErrorMessages.ValueMustBeGreaterThanZero,
                FinancialMovementErrorCode.ValueMustBeGreaterThanZero);
        }

        // the last installment of a long purchase is as far from the first one as its number
        if (Date > DateTime.UtcNow.AddYears(5).AddMonths((InstallmentNumber ?? 1) - 1))
        {
            AddNotification(nameof(Date),
                FinancialMovementErrorMessages.DateCannotBeTooFarInFuture,
                FinancialMovementErrorCode.DateCannotBeTooFarInFuture);
        }
    }

    private void ValidateInvoicePayment()
    {
        if (SubCategory != null || _lines.Count > 0 || InvoiceCardId is null || InvoiceYear is null || InvoiceMonth is not (>= 1 and <= 12))
        {
            AddNotification(nameof(InvoiceCardId), FinancialMovementErrorMessages.InvoicePaymentShape, FinancialMovementErrorCode.InvoicePaymentShape);
        }
    }

    private void ValidateCategoryOrLines()
    {
        var simple = SubCategory != null;
        var split = _lines.Count > 0;
        if (simple == split || (split && _lines.Count is < MinLines or > MaxLines))
        {
            AddNotification(nameof(Lines), FinancialMovementErrorMessages.CategoryOrLines, FinancialMovementErrorCode.CategoryOrLines);
        }

        if (!split)
        {
            return;
        }

        if (decimal.Round(_lines.Sum(x => x.Value), 2) != Value || _lines.Any(x => x.Value <= 0 || decimal.Round(x.Value, 2) != x.Value))
        {
            AddNotification(nameof(Lines), FinancialMovementErrorMessages.LinesMustAddUp, FinancialMovementErrorCode.LinesMustAddUp);
        }

        if (_lines.Any(x => x.SubCategory?.Type != Type))
        {
            AddNotification(nameof(Lines), FinancialMovementErrorMessages.LinesMixTypes, FinancialMovementErrorCode.LinesMixTypes);
        }
    }

    /// <summary>
    /// A transfer: card cash advance needs a credit card; investment transfers need a non-credit, non-invoice payment method;
    /// no category, lines, installments or recurrence.
    /// </summary>
    private void ValidateTransfer()
    {
        if (TransferKind == FinancialMovements.TransferKind.CardCashAdvance)
        {
            if (PaymentMethod is { Kind: not PaymentMethodKind.Credit })
            {
                AddNotification(nameof(PaymentMethod), FinancialMovementErrorMessages.TransferCardRequired, FinancialMovementErrorCode.TransferCardRequired);
            }
        }
        else if (TransferKind.IsInvestment())
        {
            if (PaymentMethod is { Kind: PaymentMethodKind.Credit or PaymentMethodKind.InvoicePayment })
            {
                AddNotification(nameof(PaymentMethod), FinancialMovementErrorMessages.TransferShape, FinancialMovementErrorCode.TransferShape);
            }
        }

        if (TransferKind is null || SubCategory != null || _lines.Count > 0 || Installment != null || RecurrenceId != null)
        {
            AddNotification(nameof(TransferKind), FinancialMovementErrorMessages.TransferShape, FinancialMovementErrorCode.TransferShape);
        }
    }
}
