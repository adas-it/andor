namespace Andor.Accounts.Domain.PaymentMethods;

/// <summary>
/// What a payment method is. Decides its effect on the balance: <see cref="Credit"/> goes to the card invoice,
/// <see cref="InvoicePayment"/> leaves the balance without a category, everything else leaves the balance directly.
/// </summary>
public enum PaymentMethodKind
{
    Cash = 1,
    Debit = 2,
    Credit = 3,
    Pix = 4,
    Transfer = 5,
    AutomaticDebit = 6,
    Boleto = 7,
    WithheldAtSource = 8,

    /// <summary>System method ("Pagamento de fatura"): locked, cannot be created, deactivated or deleted.</summary>
    InvoicePayment = 9,
}

public static class PaymentMethodKinds
{
    /// <summary>The kinds a person can pick when creating a payment method.</summary>
    public static bool IsSelectable(this PaymentMethodKind kind)
        => Enum.IsDefined(kind) && kind != PaymentMethodKind.InvoicePayment;

    /// <summary>Pix only exists for accounts in Brazilian reais.</summary>
    public static bool IsAvailableFor(this PaymentMethodKind kind, string? currencyIso)
        => kind != PaymentMethodKind.Pix || string.Equals(currencyIso, "BRL", StringComparison.OrdinalIgnoreCase);
}
