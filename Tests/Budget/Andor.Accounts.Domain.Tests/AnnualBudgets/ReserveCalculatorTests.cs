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
