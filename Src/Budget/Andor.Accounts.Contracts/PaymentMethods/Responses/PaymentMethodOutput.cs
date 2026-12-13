namespace Andor.Accounts.Contracts.PaymentMethods.Responses;

public record PaymentMethodOutput
{
    /// <summary>First month in which it is used (<c>yyyy-MM</c>); null when it has no start.</summary>
    public string? ValidFrom { get; init; }

    /// <summary>Last month in which it is used (<c>yyyy-MM</c>); null when it has no end.</summary>
    public string? ValidTo { get; init; }

    public string Id { get; set; } = string.Empty;

    /// <summary>Effective name (the account's override for a template).</summary>
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int? Order { get; set; }
    public bool IsTemplate { get; set; }

    /// <summary><c>PaymentMethodKind</c> (1–9).</summary>
    public int Kind { get; set; }
    public int? ClosingDay { get; set; }

    /// <summary>Credit and debit: the last 4 digits, when informed.</summary>
    public string? Last4 { get; set; }
    public int? DueDay { get; set; }
    public decimal? Limit { get; set; }
    public PaymentMethodHolderOutput? Holder { get; set; }
    public string? Color { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>System method ("Pagamento de fatura"): no toggle, no delete.</summary>
    public bool IsLocked { get; set; }

    /// <summary>False for a method of another country (Pix, boleto: BR; MB WAY, Multibanco: PT).</summary>
    public bool IsAvailable { get; set; } = true;

    /// <summary>Movements (not deleted) using it.</summary>
    public int UsageCount { get; set; }

    /// <summary>Credit only: the invoice still taking purchases.</summary>
    public OpenInvoiceOutput? OpenInvoice { get; set; }
}

public record PaymentMethodHolderOutput(string UserId, string Name, string Initials);

public record OpenInvoiceOutput(int Year, int Month, DateOnly From, DateOnly To, DateOnly DueDate, decimal Used);
