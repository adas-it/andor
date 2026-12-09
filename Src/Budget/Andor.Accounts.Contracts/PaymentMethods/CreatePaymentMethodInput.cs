namespace Andor.Accounts.Contracts.PaymentMethods;

public record CreatePaymentMethodInput
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary><c>PaymentMethodKind</c>: 1 Cash, 2 Debit, 3 Credit, 4 Pix, 5 Transfer, 6 AutomaticDebit, 7 Boleto, 8 WithheldAtSource, 10 MbWay, 11 MultibancoReference.</summary>
    public int Kind { get; set; }

    /// <summary>Credit only: 1–31.</summary>
    public int? ClosingDay { get; set; }

    /// <summary>Credit only: 1–31.</summary>
    public int? DueDay { get; set; }

    /// <summary>Credit only, ≥ 0.</summary>
    public decimal? Limit { get; set; }

    /// <summary>Credit only: a member of the account.</summary>
    public Guid? HolderUserId { get; set; }

    public string? Color { get; set; }

    /// <summary>Credit and debit only: the last 4 digits of the card (used by the AI import to recognize it).</summary>
    public string? Last4 { get; set; }

    /// <summary>Discontinued (entrada/saída); ignored.</summary>
    public int? TypeId { get; set; }
}

/// <summary>Same fields as the creation, without the kind (it never changes). A template only takes the name.</summary>
public record UpdatePaymentMethodInput
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int? ClosingDay { get; set; }
    public int? DueDay { get; set; }
    public decimal? Limit { get; set; }
    public Guid? HolderUserId { get; set; }
    public string? Color { get; set; }
    public string? Last4 { get; set; }
}

public record SetPaymentMethodActiveInput(bool IsActive);
