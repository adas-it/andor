using System.Text.Json;
using Andor.Accounts.Domain.AnnualBudgets;
using FluentAssertions;

namespace Andor.Accounts.Domain.Tests.AnnualBudgets;

public sealed class ReserveCalculatorTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static VectorsFile LoadVectors()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "RecurringMovements", "vectors.json");
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<VectorsFile>(json, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize vectors.json");
    }

    public static IEnumerable<object[]> ReserveCases()
        => LoadVectors().Reserve.Select(c => new object[] { c.Name, c });

    [Theory]
    [MemberData(nameof(ReserveCases))]
    public void Calculate_MatchesAllReferenceVectors(string _, ReserveCase tc)
    {
        var actual = ReserveCalculator.Calculate(
            tc.Input.Amounts,
            tc.Input.Payments,
            tc.Input.Opening,
            tc.Input.FirstOpenMonth);

        actual.Saved.Should().Equal(tc.Expected.Saved);
        actual.Short.Should().Equal(tc.Expected.Short);
        actual.FromSaved.Should().Equal(tc.Expected.FromSaved);
        actual.FirstShort.Should().Be(tc.Expected.FirstShort);
        actual.NeededOpening.Should().Be(tc.Expected.NeededOpening);
    }

    [Fact]
    public void Calculate_WithWrongMonthCount_Throws()
    {
        var actAmounts = () => ReserveCalculator.Calculate(new decimal[11], new decimal[12], 0m, 1);
        var actPayments = () => ReserveCalculator.Calculate(new decimal[12], new decimal[10], 0m, 1);

        actAmounts.Should().Throw<ArgumentException>();
        actPayments.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Calculate_CA41_QuarterlyBillInMarch_MatchesExpectedFromSavedAndShortage()
    {
        var plan40 = Enumerable.Repeat(40m, 12).ToArray();

        // 40/mo, 0 in Jan & Feb, 120 in Mar -> fromSaved[2] = 80, within budget (short = 0)
        var exact = ReserveCalculator.Calculate(plan40, [0, 0, 120, 0, 0, 0, 0, 0, 0, 0, 0, 0], 0m, 1);
        exact.FromSaved[2].Should().Be(80m);
        exact.Short[2].Should().Be(0m);

        // 40/mo, 0 in Jan & Feb, 126.40 in Mar -> fromSaved[2] = 80, over by 6.40
        var slight = ReserveCalculator.Calculate(plan40, [0, 0, 126.40m, 0, 0, 0, 0, 0, 0, 0, 0, 0], 0m, 1);
        slight.FromSaved[2].Should().Be(80m);
        slight.Short[2].Should().Be(6.40m);

        // Nothing saved before (0 in Jan & Feb, 40 in Mar) + 120 in Mar -> fromSaved[2] = 0, over by 80
        var nothingSaved = ReserveCalculator.Calculate(
            [0, 0, 40, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            [0, 0, 120, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            0m,
            1);
        nothingSaved.FromSaved[2].Should().Be(0m);
        nothingSaved.Short[2].Should().Be(80m);
    }

    [Theory]
    [InlineData(0, 120, 120, 0)]     // CA-42: year to March is 120 of 120, opening = 0 -> never adds monthly 80 again
    [InlineData(80, 120, 120, 0)]    // No excess -> 0
    [InlineData(80, 120, 180, 60)]   // Excess 60 < opening 80 -> 60
    [InlineData(80, 120, 250, 80)]   // Excess 130 > opening 80 -> capped at 80
    [InlineData(0, 120, 200, 0)]     // No opening -> 0 even with excess
    [InlineData(-10, 100, 150, 0)]   // Negative opening guard -> 0
    public void FromOpening_ComputesYearlyOpeningContribution(decimal opening, decimal totalPlanned, decimal totalActual, decimal expected)
    {
        ReserveCalculator.FromOpening(opening, totalPlanned, totalActual).Should().Be(expected);
    }

    public sealed record VectorsFile(List<ReserveCase> Reserve);

    public sealed record ReserveCase(string Name, ReserveInputDto Input, ReserveExpectedDto Expected);

    public sealed record ReserveInputDto(decimal[] Amounts, decimal[] Payments, decimal Opening, int FirstOpenMonth);

    public sealed record ReserveExpectedDto(
        decimal[] Saved,
        decimal[] Short,
        decimal[] FromSaved,
        int? FirstShort,
        decimal NeededOpening);
}
