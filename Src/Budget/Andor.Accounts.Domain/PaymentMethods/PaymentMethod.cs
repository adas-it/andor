using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods.Errors;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.Visuals;
using Andor.Foundation.Domain;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.PaymentMethods;

/// <summary>Card fields of a <see cref="PaymentMethodKind.Credit"/> payment method.</summary>
public sealed record CreditCardDetails(int ClosingDay, int DueDay, decimal? Limit, Guid? HolderUserId, string? Color);

public class PaymentMethod : Entity<PaymentMethodId>, ISoftDeletableEntity
{
    public AccountId? Owner { get; private set; }
    public bool IsTemplate => Owner == null;

    public Name Name { get; private set; }
    public Description Description { get; private set; }

    /// <summary>Discontinued: a payment method works for income and expenses. Kept with the old value until a cleanup.</summary>
    public MovementType Type { get; private set; }

    public PaymentMethodKind Kind { get; private set; }

    /// <summary>Credit only: 1–31; a day beyond the month's end is its last day.</summary>
    public int? ClosingDay { get; private set; }

    /// <summary>Credit only: 1–31.</summary>
    public int? DueDay { get; private set; }

    /// <summary>Credit only, optional, ≥ 0.</summary>
    public decimal? Limit { get; private set; }

    /// <summary>Credit only, optional: a member of the account.</summary>
    public Guid? HolderUserId { get; private set; }

    /// <summary><c>#RRGGBB</c>, optional.</summary>
    public string? Color { get; private set; }

    public bool IsDeleted { get; private set; }

    /// <summary>System methods ("Pagamento de fatura") cannot be edited, deactivated or deleted.</summary>
    public bool IsLocked => Kind == PaymentMethodKind.InvoicePayment;

    public bool IsCredit => Kind == PaymentMethodKind.Credit;

    protected PaymentMethod()
    {
        Name = Name.Empty;
        Description = Description.Empty;
        Type = MovementType.Undefined;
        Kind = PaymentMethodKind.Transfer;
    }

    private PaymentMethod(PaymentMethodId id, Name name, Description description, PaymentMethodKind kind, AccountId? owner)
    {
        Id = id;
        Name = name;
        Description = description ?? Description.Empty;
        Kind = kind;
        Type = MovementType.Undefined;
        Owner = owner;
    }

    public static (DomainResult, PaymentMethod?) New(
        PaymentMethodId id,
        Name name,
        Description description,
        PaymentMethodKind kind,
        AccountId? owner,
        CreditCardDetails? card = null,
        string? color = null)
    {
        var entity = new PaymentMethod(id, name, description, kind, owner);
        entity.ApplyDetails(card, color);
        var result = entity.Validate();

        return result.IsFailure
            ? (result, null)
            : (result, entity);
    }

    public static (DomainResult, PaymentMethod?) New(
        Name name,
        Description description,
        PaymentMethodKind kind,
        AccountId? owner,
        CreditCardDetails? card = null,
        string? color = null)
        => New(PaymentMethodId.New(), name, description, kind, owner, card, color);

    /// <summary>Legacy shape (entrada/saída). The type no longer matters; the kind defaults to cash.</summary>
    public static (DomainResult, PaymentMethod?) New(
        Name name,
        Description description,
        MovementType type,
        AccountId? owner)
    {
        var (result, entity) = New(PaymentMethodId.New(), name, description, PaymentMethodKind.Cash, owner);
        if (entity != null)
        {
            entity.Type = type;
        }

        return (result, entity);
    }

    /// <summary>Legacy shape used by the template fixtures.</summary>
    public static (DomainResult, PaymentMethod?) New(
        PaymentMethodId id,
        Name name,
        Description description,
        MovementType type,
        AccountId? owner)
    {
        var (result, entity) = New(id, name, description, PaymentMethodKind.Cash, owner);
        if (entity != null)
        {
            entity.Type = type;
        }

        return (result, entity);
    }

    /// <summary>Edits a custom payment method. The kind never changes after creation.</summary>
    public DomainResult Update(Name name, Description? description, CreditCardDetails? card, string? color)
    {
        var previous = (Name, Description, ClosingDay, DueDay, Limit, HolderUserId, Color);

        Name = name;
        Description = description ?? Description.Empty;
        ApplyDetails(card, color);

        var result = Validate();
        if (result.IsFailure)
        {
            (Name, Description, ClosingDay, DueDay, Limit, HolderUserId, Color) = previous;
        }

        return result;
    }

    private void ApplyDetails(CreditCardDetails? card, string? color)
    {
        Color = string.IsNullOrWhiteSpace(color) ? (card?.Color is { Length: > 0 } c ? c : null) : color;
        if (IsCredit && card != null)
        {
            ClosingDay = card.ClosingDay;
            DueDay = card.DueDay;
            Limit = card.Limit;
            HolderUserId = card.HolderUserId;
        }
        else if (!IsCredit)
        {
            ClosingDay = null;
            DueDay = null;
            Limit = null;
            HolderUserId = null;
        }
    }

    public DomainResult SoftDelete()
    {
        IsDeleted = true;
        return DomainResult.Success();
    }

    public DomainResult Restore()
    {
        IsDeleted = false;
        return DomainResult.Success();
    }

    protected override DomainResult Validate()
    {
        AddNotification(Name.NotNull());

        if (!Enum.IsDefined(Kind))
        {
            AddNotification(nameof(Kind), PaymentMethodErrorMessages.InvalidKind, PaymentMethodErrorCode.InvalidKind);
        }

        if (IsCredit)
        {
            if (ClosingDay is not (>= 1 and <= 31) || DueDay is not (>= 1 and <= 31))
            {
                AddNotification(nameof(ClosingDay), PaymentMethodErrorMessages.InvalidCardDays, PaymentMethodErrorCode.InvalidCardDays);
            }

            if (Limit is < 0)
            {
                AddNotification(nameof(Limit), PaymentMethodErrorMessages.InvalidLimit, PaymentMethodErrorCode.InvalidLimit);
            }
        }

        if (Color != null && !HexColor.IsValid(Color))
        {
            AddNotification(nameof(Color), PaymentMethodErrorMessages.InvalidColor, PaymentMethodErrorCode.InvalidColor);
        }

        return base.Validate();
    }
}
