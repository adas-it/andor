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
    /// <summary>Only needed without subcategory/lines; an invoice payment is always an expense.</summary>
    MovementType? Type = null,
    /// <summary>Credit purchase (computed from the closing day when null) or the month an invoice payment pays.</summary>
    InvoicePeriod.Invoice? Invoice = null,
    /// <summary>The card an invoice payment pays.</summary>
    PaymentMethod? InvoiceCard = null,
    MovementInstallment? Installment = null,
    Guid? RecurrenceId = null);

/// <summary>
/// An income or expense of an account. Simple (one subcategory) or split in lines; a credit card purchase lands in an
/// invoice and does not leave the balance; an invoice payment leaves the balance and has no category.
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

    public PaymentMethod PaymentMethod { get; private set; }

    /// <summary>Invoice payment: the card being paid. (A credit purchase's card is its payment method.)</summary>
    public PaymentMethodId? InvoiceCardId { get; private set; }

    public int? InvoiceYear { get; private set; }

    public int? InvoiceMonth { get; private set; }

    public MovementInstallment? Installment { get; private set; }

    public Guid? RecurrenceId { get; private set; }

    /// <summary>The spreadsheet import that created it (<c>Origin = SpreadsheetImport</c>).</summary>
    public Guid? ImportBatchId { get; private set; }

    public void MarkImported(Guid batchId) => ImportBatchId = batchId;

    public MovementOrigin Origin { get; private set; } = MovementOrigin.Manual;

    /// <summary>The imported file name, when there is one.</summary>
    public string? OriginDetail { get; private set; }

    public AccountId AccountId { get; private set; }

    public Account Account { get; private set; }

    public decimal Value { get; private set; }

    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }
    public DateTime? UpdatedAt { get; private set; }
    public Guid? DeletedByUserId { get; private set; }
    public DateTime? DeletedAt { get; private set; }

    public bool IsDeleted { get; private set; }

    public bool IsCreditPurchase => PaymentMethod?.Kind == PaymentMethodKind.Credit;

    public bool IsInvoicePayment => PaymentMethod?.Kind == PaymentMethodKind.InvoicePayment;

    /// <summary>A card purchase does not leave the balance (its invoice payment does).</summary>
    public bool AffectsBalance => !IsCreditPurchase;

    /// <summary>An invoice payment does not count in the categories (its purchases already do).</summary>
    public bool CountsInCategories => !IsInvoicePayment;

    public bool IsSplit => _lines.Count > 0;

    /// <summary>The last edit was made by someone other than the creator.</summary>
    public bool EditedByOther => UpdatedByUserId is { } editor && editor != CreatedByUserId;

    public DateTime? PurgeAt => DeletedAt?.AddDays(TrashDays);

    /// <summary>
    /// What the movement adds to each subcategory in the category reports: the lines of a split movement, the single
    /// subcategory otherwise, nothing for an invoice payment (its purchases already count).
    /// </summary>
    public IEnumerable<(SubCategory SubCategory, decimal Value)> CategoryParts()
    {
        if (!CountsInCategories)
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
            yield return (SubCategory, Value);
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
        entity.Apply(details, utcNow);
        var result = entity.Validate();

        return result.IsFailure ? (result, null) : (result, entity);
    }

    /// <summary>Legacy shape (simple movement, name = description).</summary>
    public static (DomainResult, FinancialMovement?) New(
        FinancialMovementId id,
        DateTime date,
        string? description,
        SubCategory subCategory,
        PaymentMethod paymentMethod,
        Account account,
        decimal value,
        MovementStatus? status = null)
        => Create(id, new MovementDetails(date, description, description, value, paymentMethod, status ?? MovementStatus.Expected,
            SubCategory: subCategory), account, Guid.Empty, DateTime.UtcNow);

    public static (DomainResult, FinancialMovement?) New(
        DateTime date,
        string? description,
        SubCategory subCategory,
        PaymentMethod paymentMethod,
        Account account,
        decimal value,
        MovementStatus? status = null)
        => New(FinancialMovementId.New(), date, description, subCategory, paymentMethod, account, value, status);

    /// <summary>Replaces the movement's fields, keeping its identity and origin. Fields stay as they were when invalid.</summary>
    public DomainResult Update(MovementDetails details, Guid userId, DateTime utcNow)
    {
        var snapshot = Snapshot();
        Apply(details, utcNow);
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

    /// <summary>Legacy shape kept for the old dialog: simple movement, name unchanged unless empty.</summary>
    public DomainResult Edit(
        DateTime date,
        string? description,
        SubCategory subCategory,
        PaymentMethod paymentMethod,
        decimal value,
        MovementStatus? status)
        => Update(new MovementDetails(date, string.IsNullOrWhiteSpace(Name) ? description : Name, description, value, paymentMethod,
            status ?? MovementStatus.Expected, SubCategory: subCategory), UpdatedByUserId ?? CreatedByUserId, DateTime.UtcNow);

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

    private void Apply(MovementDetails details, DateTime utcNow)
    {
        Date = details.Date;
        Name = (details.Name ?? string.Empty).Trim();
        Description = string.IsNullOrWhiteSpace(details.Description) ? null : details.Description.Trim();
        Value = details.Value;
        PaymentMethod = details.PaymentMethod;
        PaymentMethodId = details.PaymentMethod?.Id ?? PaymentMethodId;
        Installment = details.Installment;
        RecurrenceId = details.RecurrenceId;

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

        Type = IsInvoicePayment
            ? MovementType.MoneySpending
            : details.SubCategory?.Type ?? details.Lines?.FirstOrDefault()?.SubCategory.Type ?? details.Type ?? MovementType.Undefined;

        InvoiceCardId = null;
        InvoiceYear = null;
        InvoiceMonth = null;
        if (IsCreditPurchase && PaymentMethod.ClosingDay is { } closing)
        {
            var invoice = details.Invoice ?? InvoicePeriod.ForPurchase(details.Date, closing);
            InvoiceYear = invoice.Year;
            InvoiceMonth = invoice.Month;
        }
        else if (IsInvoicePayment && details.Invoice is { } paid)
        {
            InvoiceCardId = details.InvoiceCard?.Id;
            InvoiceYear = paid.Year;
            InvoiceMonth = paid.Month;
        }

        // A card purchase is realized once its date arrives; only recurrences/imports create future ones.
        Status = IsCreditPurchase
            ? (DateOnly.FromDateTime(details.Date) <= DateOnly.FromDateTime(utcNow) ? MovementStatus.Accomplished : MovementStatus.Expected)
            : details.Status ?? MovementStatus.Expected;

        if (IsInvoicePayment && details.InvoiceCard is { Kind: not PaymentMethodKind.Credit })
        {
            InvoiceCardId = null;
        }
    }

    private object Snapshot()
        => (Date, Name, Description, Value, PaymentMethod, PaymentMethodId, SubCategory, SubCategoryId, Type, Status,
            InvoiceCardId, InvoiceYear, InvoiceMonth, Installment, RecurrenceId, _lines.ToList());

    private void Restore(object snapshot)
    {
        var s = ((DateTime, string, string?, decimal, PaymentMethod, PaymentMethodId, SubCategory?, SubCategoryId?, MovementType,
            MovementStatus, PaymentMethodId?, int?, int?, MovementInstallment?, Guid?, List<FinancialMovementLine>))snapshot;
        (Date, Name, Description, Value, PaymentMethod, PaymentMethodId, SubCategory, SubCategoryId, Type, Status,
            InvoiceCardId, InvoiceYear, InvoiceMonth, Installment, RecurrenceId, _) = s;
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

        if (Value <= 0 || decimal.Round(Value, 2) != Value)
        {
            AddNotification(nameof(Value),
                FinancialMovementErrorMessages.ValueMustBeGreaterThanZero,
                FinancialMovementErrorCode.ValueMustBeGreaterThanZero);
        }

        if (Date > DateTime.UtcNow.AddYears(5))
        {
            AddNotification(nameof(Date),
                FinancialMovementErrorMessages.DateCannotBeTooFarInFuture,
                FinancialMovementErrorCode.DateCannotBeTooFarInFuture);
        }

        if (IsInvoicePayment)
        {
            if (SubCategory != null || _lines.Count > 0 || InvoiceCardId is null || InvoiceYear is null || InvoiceMonth is not (>= 1 and <= 12))
            {
                AddNotification(nameof(InvoiceCardId), FinancialMovementErrorMessages.InvoicePaymentShape, FinancialMovementErrorCode.InvoicePaymentShape);
            }
        }
        else
        {
            var simple = SubCategory != null;
            var split = _lines.Count > 0;
            if (simple == split || (split && _lines.Count is < MinLines or > MaxLines))
            {
                AddNotification(nameof(Lines), FinancialMovementErrorMessages.CategoryOrLines, FinancialMovementErrorCode.CategoryOrLines);
            }

            if (split)
            {
                if (decimal.Round(_lines.Sum(x => x.Value), 2) != Value || _lines.Any(x => x.Value <= 0 || decimal.Round(x.Value, 2) != x.Value))
                {
                    AddNotification(nameof(Lines), FinancialMovementErrorMessages.LinesMustAddUp, FinancialMovementErrorCode.LinesMustAddUp);
                }

                if (_lines.Any(x => x.SubCategory?.Type != Type))
                {
                    AddNotification(nameof(Lines), FinancialMovementErrorMessages.LinesMixTypes, FinancialMovementErrorCode.LinesMixTypes);
                }
            }
        }

        if (IsCreditPurchase && (InvoiceYear is null || InvoiceMonth is not (>= 1 and <= 12)))
        {
            AddNotification(nameof(InvoiceMonth), FinancialMovementErrorMessages.InvoiceRequired, FinancialMovementErrorCode.InvoiceRequired);
        }

        if (Installment is { } installment && (installment.Total is < 2 or > 120 || installment.Number < 1 || installment.Number > installment.Total))
        {
            AddNotification(nameof(Installment), FinancialMovementErrorMessages.InvalidInstallment, FinancialMovementErrorCode.InvalidInstallment);
        }

        return base.Validate();
    }
}
