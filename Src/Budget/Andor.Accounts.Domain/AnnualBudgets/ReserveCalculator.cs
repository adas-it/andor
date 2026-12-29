namespace Andor.Accounts.Domain.AnnualBudgets;

/// <summary>Result of the yearly reserve calculation for one subcategory.</summary>
public sealed record ReserveResult(
    decimal[] Saved,
    decimal[] Short,
    decimal[] FromSaved,
    int? FirstShort,
    decimal NeededOpening);

/// <summary>
/// Pure reserve ("Guardado") calculation for one subcategory in one year.
/// Matches <c>specs/repeticao-e-reserva/reference/reserve.ts</c> and <c>vectors.json</c>.
/// </summary>
public static class ReserveCalculator
{
    private const int Months = AnnualBudget.Months;

    public static ReserveResult Calculate(
        IReadOnlyList<decimal> amounts,
        IReadOnlyList<decimal> payments,
        decimal opening,
        int firstOpenMonth)
    {
        if (amounts.Count != Months)
        {
            throw new ArgumentException($"Expected {Months} monthly amounts.", nameof(amounts));
        }

        if (payments.Count != Months)
        {
            throw new ArgumentException($"Expected {Months} monthly payments.", nameof(payments));
        }

        var have = ToCents(opening);
        var saved = new decimal[Months];
        var shortArr = new decimal[Months];
        var fromSaved = new decimal[Months];

        for (var m = 0; m < Months; m++)
        {
            var before = have;
            var amountCents = ToCents(amounts[m]);
            var paymentCents = ToCents(payments[m]);
            var left = before + amountCents - paymentCents;
            have = Math.Max(0L, left);

            saved[m] = have / 100m;
            shortArr[m] = Math.Max(0L, -left) / 100m;
            fromSaved[m] = Math.Min(before, Math.Max(0L, paymentCents - amountCents)) / 100m;
        }

        var need = 0L;
        for (var m = Months - 1; m >= 0; m--)
        {
            var gap = ToCents(payments[m]) - ToCents(amounts[m]);
            if (m + 1 >= firstOpenMonth || need > 0)
            {
                need = Math.Max(0L, need + gap);
            }
        }

        int? firstShort = null;
        for (var m = 0; m < Months; m++)
        {
            if (m + 1 >= firstOpenMonth && shortArr[m] > 0m)
            {
                firstShort = m + 1;
                break;
            }
        }

        return new ReserveResult(saved, shortArr, fromSaved, firstShort, need / 100m);
    }

    private static long ToCents(decimal value)
        => (long)Math.Round(value * 100m, MidpointRounding.AwayFromZero);
}
