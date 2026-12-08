namespace Andor.Foundation.Domain.ValuesObjects;

/// <summary>
/// The countries the product adapts to (ISO 3166-1 alpha-2). <see cref="Other"/> gets only what works everywhere.
/// A person's country picks the privacy rules; an account's country picks its payment methods.
/// </summary>
public static class Countries
{
    public const string Brazil = "BR";
    public const string Portugal = "PT";
    public const string Other = "ZZ";

    public const int CodeLength = 2;

    public static bool IsSupported(string? code) => code is Brazil or Portugal or Other;

    /// <summary>The supported code for what a client sent; anything unknown is <see cref="Other"/>, nothing is null.</summary>
    public static string? Normalize(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var upper = code.Trim().ToUpperInvariant();
        return IsSupported(upper) ? upper : Other;
    }

    /// <summary>The best guess when only the currency is known.</summary>
    public static string FromCurrency(string? currencyIso) => currencyIso?.ToUpperInvariant() switch
    {
        "BRL" => Brazil,
        "EUR" => Portugal,
        _ => Other,
    };

    /// <summary>The currency a first account starts with.</summary>
    public static string CurrencyOf(string? country) => country switch
    {
        Portugal => "EUR",
        Other => "USD",
        _ => "BRL",
    };
}
