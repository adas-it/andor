using System.Globalization;

namespace Andor.Accounts.RestApi;

internal static class PeriodInput
{
    /// <summary><c>yyyy-MM</c>, or null / empty for an open end.</summary>
    public static bool TryMonth(string? text, out DateOnly? month)
    {
        month = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!DateOnly.TryParseExact(text, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        month = parsed;
        return true;
    }
}
