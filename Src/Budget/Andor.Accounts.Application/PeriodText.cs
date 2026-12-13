using System.Globalization;

namespace Andor.Accounts.Application;

/// <summary>The <c>yyyy-MM</c> months of the outputs, back as dates.</summary>
internal static class PeriodText
{
    public static DateOnly? Month(string? text)
        => DateOnly.TryParseExact(text, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) ? month : null;

    /// <summary>A subcategory is used when both it and its category are: the later start and the earlier end.</summary>
    public static (DateOnly? From, DateOnly? To) Both((string? From, string? To) sub, (string? From, string? To) category)
    {
        var from = new[] { Month(sub.From), Month(category.From) }.Max();
        var to = new[] { Month(sub.To), Month(category.To) }.Min();
        return (from, to);
    }
}
