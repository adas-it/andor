using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;

namespace Andor.Accounts.Application.Commands.Contracts;

/// <summary>Which installments an edit of one of them reaches: itself, itself and the later ones, or every one.</summary>
public enum InstallmentScope
{
    This,
    Following,
    All,
}

public sealed record MovementLineData(SubCategoryId SubCategoryId, decimal Value, string? Description);

/// <summary>A movement as sent by the client: ids, resolved against the account by the actor.</summary>
public sealed record MovementData(
    DateTime Date,
    string? Name,
    string? Description,
    decimal Value,
    MovementStatus? Status,
    SubCategoryId? SubCategoryId,
    IReadOnlyList<MovementLineData>? Lines,
    PaymentMethodId PaymentMethodId,
    InvoicePeriod.Invoice? Invoice = null,
    PaymentMethodId? InvoiceCardId = null,
    MovementInstallment? Installment = null,
    Guid? RecurrenceId = null)
{
    /// <summary>
    /// <see cref="Domain.MovementTypes.MovementType.Transfer"/> for a transfer; null derives it from the subcategory or
    /// lines. On an edit, null keeps the movement's own type (it never changes).
    /// </summary>
    public Andor.Accounts.Domain.MovementTypes.MovementType? Type { get; init; }

    /// <summary>The kind of a transfer; on an edit, null keeps the movement's own.</summary>
    public TransferKind? TransferKind { get; init; }

    /// <summary>Set by the server when a payslip is saved or repeats; never read from a request.</summary>
    public Guid? PayslipId { get; init; }

    /// <summary>What was not paid; on an edit, null removes it.</summary>
    public MovementDiscount? Discount { get; init; }

    /// <summary>A credit on a card invoice; on an edit, null keeps the movement's own.</summary>
    public CardCredit? CardCredit { get; init; }

    /// <summary>Planned movement realized by itself on its date; null: the default of the method on creation, the current value on an edit.</summary>
    public bool? AutoRealize { get; init; }

    /// <summary>ID-only reference to an Asset in the Assets module.</summary>
    public Guid? AssetId { get; init; }

    /// <summary>How this movement relates to the linked Asset.</summary>
    public AssetMovementRole? AssetRole { get; init; }

    /// <summary>ID-only reference to a Goal in the Goals module.</summary>
    public Guid? GoalId { get; init; }

    /// <summary>ID-only reference to a PlanningTask in the Tasks module.</summary>
    public Guid? PlanningTaskId { get; init; }

    /// <summary>Date of the recurrence rule that this movement fulfils.</summary>
    public DateOnly? RecurrenceDate { get; init; }
}

public record AddFinancialMovementCommand(
    AccountId Id,
    MovementData Data,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    public FinancialMovementId FinancialMovementId { get; init; } = FinancialMovementId.New();
    public MovementOrigin Origin { get; init; } = MovementOrigin.Manual;
    public string? OriginDetail { get; init; }

    /// <summary>"Repeat every month": creates the recurrence and links this movement to it.</summary>
    public bool RepeatMonthly { get; init; }

    /// <summary>Explicit <c>repeatMonthly: false</c> in the request (contradicts a non-null <see cref="Repeat"/>).</summary>
    public bool RepeatMonthlyDisabled { get; init; }

    /// <summary>Calendar repetition rule (week, month, or year).</summary>
    public Andor.Accounts.Contracts.FinancialMovements.Resquests.MovementRepeatInput? Repeat { get; init; }

    public bool HasRepeat => RepeatMonthly || Repeat is not null;

    /// <summary>Card cash advance: its fee, created as a second movement (an expense) in the same unit of work.</summary>
    public decimal? FeeValue { get; init; }

    /// <summary>The fee's name, in the language of the request.</summary>
    public string FeeName { get; init; } = "Cash advance fee";

    /// <summary>The fee launched later for a card cash advance ("Lançar taxa"): the advance it belongs to.</summary>
    public FinancialMovementId? ParentMovementId { get; init; }

    /// <summary>A card purchase in installments: one movement per invoice, created together.</summary>
    public Andor.Accounts.Domain.Accounts.InstallmentPurchase? Installments { get; init; }

    /// <summary>A purchase paid with 2 or 3 methods: one movement per payment (the last takes the rest of the total).</summary>
    public IReadOnlyList<MovementPaymentRequest>? Payments { get; init; }
}

/// <summary>One payment of a split purchase; a null value is "the rest" (only the last one).</summary>
public sealed record MovementPaymentRequest(PaymentMethodId PaymentMethodId, decimal? Value, Domain.Accounts.InstallmentPurchase? Installments = null,
    InvoicePeriod.Invoice? Invoice = null);

/// <summary>
/// A few fields of a movement changed through an assistant (Claude over MCP, or Larito's chat); null keeps what the
/// movement has.
/// </summary>
public record PatchFinancialMovementCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    public string? Name { get; init; }

    public string? Description { get; init; }

    public decimal? Value { get; init; }

    public DateOnly? Date { get; init; }

    public Domain.SubCategories.ValueObjects.SubCategoryId? SubCategoryId { get; init; }

    /// <summary>Replaces the split lines of a movement; when Value is null, derives Value from the sum of Lines.</summary>
    public IReadOnlyList<MovementLineData>? Lines { get; init; }

    /// <summary>Sets or replaces the discount/cashback of an expense movement; null keeps the existing one unless <see cref="ClearDiscount"/> is true.</summary>
    public MovementDiscount? Discount { get; init; }

    /// <summary>Removes any existing discount/cashback (and its cashback credit child).</summary>
    public bool ClearDiscount { get; init; }

    /// <summary>Edit of a recurring movement: applies to the template and later non-realized occurrences.</summary>
    public bool ApplyToFuture { get; init; }

    /// <summary>Starts repeating with this rule, or changes the rule from this movement on.</summary>
    public Andor.Accounts.Contracts.FinancialMovements.Resquests.MovementRepeatInput? Repeat { get; init; }

    /// <summary>Stops repeating from this movement on.</summary>
    public bool StopRepeating { get; init; }

    /// <summary>Which assistant, for the history of the movement.</summary>
    public required string OriginDetail { get; init; }

    /// <summary>Installments: which others of the purchase get the same edit (name, description and category).</summary>
    public InstallmentScope Scope { get; init; }
}

public record EditFinancialMovementCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    MovementData Data,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    /// <summary>The <c>X-Client: mobile</c> header (history origin).</summary>
    public bool Mobile { get; init; }

    /// <summary>Who edited on the person's behalf, shown in the history (<c>claude</c>).</summary>
    public string? OriginDetail { get; init; }

    /// <summary>True starts repeating, false stops (from this month), null keeps it as it is.</summary>
    public bool? RepeatMonthly { get; init; }

    /// <summary>Calendar repetition rule (week, month, or year).</summary>
    public Andor.Accounts.Contracts.FinancialMovements.Resquests.MovementRepeatInput? Repeat { get; init; }

    /// <summary>"Este e os próximos": the recurrence and its future planned movements follow this edit.</summary>
    public bool ApplyToFuture { get; init; }

    /// <summary>Installments: which others of the series get the same edit.</summary>
    public InstallmentScope Scope { get; init; }

    /// <summary>Installments: new dates and values of the series.</summary>
    public IReadOnlyList<Domain.Accounts.InstallmentPlanRow>? Plan { get; init; }

    /// <summary>A purchase paid with more than one method: all its payments, as they should be after the edit.</summary>
    public IReadOnlyList<MovementPaymentRequest>? Payments { get; init; }

    /// <summary>
    /// Turns a single card expense, or a card cash advance, into installments: the edited movement becomes the first
    /// installment (or the advance is repaid in parts) and the others are created.
    /// </summary>
    public Andor.Accounts.Domain.Accounts.InstallmentPurchase? Installments { get; init; }

    /// <summary>Card cash advance: the fee it should have (0 = none); null keeps it.</summary>
    public decimal? FeeValue { get; init; }

    /// <summary>Name of the fee when this edit creates it.</summary>
    public string FeeName { get; init; } = string.Empty;
}

/// <summary>One income or deduction of an edited payslip; a null id is a new one.</summary>
public sealed record PayslipMovementData(FinancialMovementId? FinancialMovementId, string? Name, string? Description, decimal Value,
    SubCategoryId? SubCategoryId, IReadOnlyList<MovementLineData>? Lines, PaymentMethodId PaymentMethodId);

/// <summary>A payslip edited as one thing, from any of its movements: all or nothing.</summary>
public record EditPayslipCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    DateTime Date,
    MovementStatus? Status,
    IReadOnlyList<PayslipMovementData> Movements,
    IReadOnlyList<FinancialMovementId> Removed,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    /// <summary>The <c>X-Client: mobile</c> header (history origin).</summary>
    public bool Mobile { get; init; }

    /// <summary>True starts repeating, false stops (from this month), null keeps it as it is.</summary>
    public bool? RepeatMonthly { get; init; }

    /// <summary>It marks itself as realized on its date; null keeps it as it is.</summary>
    public bool? AutoRealize { get; init; }

    /// <summary>"Este e os próximos": the recurrences and their future planned movements follow this edit.</summary>
    public bool ApplyToFuture { get; init; }
}

/// <summary>Keeps the planned movements of the next months of each active recurrence (daily job, idempotent).</summary>
public record GenerateRecurringMovementsCommand(AccountId Id, CancellationToken CancellationToken) : ICommands<AccountId>
{
    /// <summary>The job acts as the system; movements are authored by whoever created each recurrence.</summary>
    public ApplicationUser CurrentUser { get; init; } = new(Guid.Empty, "system", false, string.Empty);
}

/// <summary>
/// The daily job: realizes the planned movements set to realize themselves whose day has come, through the account's
/// actor so history and events are raised as for any edit. Replies with the movements realized.
/// </summary>
public record RealizeDueMovementsCommand(AccountId Id, DateOnly Today, CancellationToken CancellationToken) : ICommands<AccountId>
{
    public ApplicationUser CurrentUser { get; init; } = new(Guid.Empty, "system", false, string.Empty);
}

/// <summary>A planned movement that the system marked as realized.</summary>
public sealed record RealizedMovement(Guid Id, string Name, decimal Value, DateTime Date);

/// <summary>Stops a recurrence from this month and removes its future planned movements nobody edited.</summary>
public record StopRecurringMovementCommand(AccountId Id, Guid RecurrenceId, ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record DeleteFinancialMovementCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    public bool Mobile { get; init; }

    /// <summary>Installments: the following ones of the series are deleted too.</summary>
    public bool FollowingInstallments { get; init; }
}

public record RestoreFinancialMovementCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>
{
    public bool Mobile { get; init; }
}

/// <summary>Restores the values before the movement's last edit (spec "Restaurar a versão anterior").</summary>
public record RevertFinancialMovementEditCommand(
    AccountId Id,
    FinancialMovementId FinancialMovementId,
    Guid EventId,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;
