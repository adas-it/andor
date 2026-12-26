using Andor.Accounts.Application.Import;

namespace Andor.Accounts.Application.Ai.Documents;

/// <summary>Compares what documents and people call the same thing: no accents, case, punctuation or word endings.</summary>
public static class DocumentNames
{
    private const int MinWord = 3;
    private const int MinTaxId = 5;

    public static IReadOnlySet<string> Words(string? text)
        => new string([.. MovementNames.Fold(text).Select(c => char.IsLetterOrDigit(c) ? c : ' ')])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    private static bool SameWord(string a, string b)
        => a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal);

    /// <summary>
    /// Every word of <paramref name="match"/> is in <paramref name="label"/>, abbreviated or not ("vale alimentação" in
    /// "DESC. VALE ALIM."). Short words (de, da) do not count.
    /// </summary>
    public static bool Covers(string? match, string? label)
    {
        var wanted = Words(match).Where(w => w.Length >= MinWord).ToList();
        var printed = Words(label).Where(w => w.Length >= MinWord).ToList();
        return wanted.Count > 0 && wanted.All(w => printed.Any(p => SameWord(w, p)));
    }

    /// <summary>The names are of the same supplier: the words of one are all in the other ("Energy Co" and "ENERGY CO HOLDING, S.A.").</summary>
    public static bool SameSupplier(string? a, string? b)
    {
        var (first, second) = (Long(a), Long(b));
        return first.Count > 0 && second.Count > 0 && (first.IsSubsetOf(second) || second.IsSubsetOf(first));

        static HashSet<string> Long(string? name) => Words(name).Where(w => w.Length >= MinWord).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The digits of a tax number: with or without the country, dots and dashes it is the same one.</summary>
    public static bool SameTaxId(string? a, string? b)
    {
        var (first, second) = (Digits(a), Digits(b));
        return first.Length >= MinTaxId && first == second;

        static string Digits(string? id) => new([.. (id ?? string.Empty).Where(char.IsAsciiDigit)]);
    }
}
