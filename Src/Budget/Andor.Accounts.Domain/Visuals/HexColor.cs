using System.Text.RegularExpressions;

namespace Andor.Accounts.Domain.Visuals;

/// <summary>Colors and icons chosen in the app (categories, cards).</summary>
public static partial class HexColor
{
    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex Pattern();

    /// <summary><c>#RRGGBB</c>.</summary>
    public static bool IsValid(string? value) => value != null && Pattern().IsMatch(value);
}

public static class IconKey
{
    public const int MaxLength = 64;

    /// <summary>An icon key of the design (<c>ShoppingCart</c>) or of the old picker (<c>local_grocery_store</c>).</summary>
    public static bool IsValid(string? value)
        => value is { Length: > 0 and <= MaxLength } && value.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-');
}
