using Andor.Foundation.Domain.ValuesObjects;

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

    MbWay = 10,

    /// <summary>Portuguese "referência Multibanco" (entity + reference).</summary>
    MultibancoReference = 11,
}

public static class PaymentMethodKinds
{
    /// <summary>The kinds a person can pick when creating a payment method.</summary>
    public static bool IsSelectable(this PaymentMethodKind kind)
        => Enum.IsDefined(kind) && kind != PaymentMethodKind.InvoicePayment;

    /// <summary>The only country a kind exists in; null when it works everywhere.</summary>
    public static string? CountryOf(this PaymentMethodKind kind) => kind switch
    {
        PaymentMethodKind.Pix or PaymentMethodKind.Boleto => Countries.Brazil,
        PaymentMethodKind.MbWay or PaymentMethodKind.MultibancoReference => Countries.Portugal,
        _ => null,
    };

    public static bool IsAvailableFor(this PaymentMethodKind kind, string? accountCountry)
        => kind.CountryOf() is not { } country || country == accountCountry;
}
