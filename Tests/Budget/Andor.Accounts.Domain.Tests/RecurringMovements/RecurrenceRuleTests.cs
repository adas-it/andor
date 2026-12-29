using System.Text.Json;
using System.Text.Json.Serialization;
using Andor.Accounts.Domain.RecurringMovements;
using FluentAssertions;

namespace Andor.Accounts.Domain.Tests.RecurringMovements;

public sealed class RecurrenceRuleTests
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

    private static RecurrenceRule ParseRule(RuleDto dto)
    {
        var endDate = dto.End?.Kind == "date" && dto.End.Date is not null ? DateOnly.Parse(dto.End.Date) : (DateOnly?)null;
        var count = dto.End?.Kind == "count" ? dto.End.Count : null;
        RecurrenceRule.TryCreate(
            dto.Unit,
            dto.Every,
            dto.Weekdays,
            dto.MonthBy,
            endDate,
            count,
            out var rule).Should().BeTrue($"rule {JsonSerializer.Serialize(dto)} should be valid");

        return rule! with
        {
            DayOfMonth = dto.DayOfMonth,
            WeekOrdinal = dto.WeekOrdinal is { } ord ? (byte)ord : null,
        };
    }

    public static IEnumerable<object[]> DatesCases()
        => LoadVectors().Dates.Select(c => new object[] { c.Name, c });

    public static IEnumerable<object[]> MonthlyAmountCases()
        => LoadVectors().MonthlyAmount.Select(c => new object[] { c.Name, c });

    [Theory]
    [MemberData(nameof(DatesCases))]
    public void DatesUntil_and_IsLongInterval_match_reference_vectors(string _, DatesCase tc)
    {
        var rule = ParseRule(tc.Rule);
        var actual = rule.DatesUntil(DateOnly.Parse(tc.Start), DateOnly.Parse(tc.To))
            .Select(d => d.ToString("yyyy-MM-dd"))
            .ToArray();

        actual.Should().Equal(tc.Expected);
        rule.IsLongInterval.Should().Be(tc.LongInterval);
    }

    [Theory]
    [MemberData(nameof(MonthlyAmountCases))]
    public void MonthlyAmount_matches_reference_vectors(string _, MonthlyAmountCase tc)
    {
        var rule = ParseRule(tc.Rule);
        var actual = rule.MonthlyAmount(tc.Value, DateOnly.Parse(tc.Start), tc.Year);

        actual.Should().Be(tc.Expected);
    }

    [Theory]
    [InlineData("day", 1, null, "day", null, null)]
    [InlineData("month", 0, null, "day", null, null)]
    [InlineData("month", 100, null, "day", null, null)]
    [InlineData("month", 1, null, "invalid", null, null)]
    [InlineData("week", 1, new int[0], "day", null, null)]
    [InlineData("week", 1, new[] { 7 }, "day", null, null)]
    [InlineData("week", 1, new[] { -1 }, "day", null, null)]
    [InlineData("month", 1, null, "day", "2027-06-01", 5)]
    [InlineData("month", 1, null, "day", null, 0)]
    [InlineData("month", 1, null, "day", null, 1000)]
    public void TryCreate_rejects_invalid_rules(string unit, int every, int[]? weekdays, string? monthBy, string? endDate, int? count)
    {
        var ok = RecurrenceRule.TryCreate(
            unit,
            every,
            weekdays,
            monthBy,
            endDate is { } ed ? DateOnly.Parse(ed) : null,
            count,
            out var rule);

        ok.Should().BeFalse();
        rule.Should().BeNull();
    }

    [Fact]
    public void FirstDateOnOrAfter_moves_weekday_mismatch_to_next_matching_weekday()
    {
        // 2027-01-05 is Tuesday; rule is Mon/Thu (1, 4) -> first date on or after is Thu 2027-01-07
        RecurrenceRule.TryCreate("week", 1, [1, 4], "day", null, null, out var rule).Should().BeTrue();
        rule!.FirstDateOnOrAfter(new DateOnly(2027, 1, 5)).Should().Be(new DateOnly(2027, 1, 7));
    }

    [Fact]
    public void SameRuleAs_ignores_anchors_and_compares_rule_fields()
    {
        var a = new RecurrenceRule(RecurrenceUnit.Month, 1, 0, RecurrenceMonthBy.Day, DayOfMonth: 31);
        var b = new RecurrenceRule(RecurrenceUnit.Month, 1, 0, RecurrenceMonthBy.Day, DayOfMonth: 28);
        var c = new RecurrenceRule(RecurrenceUnit.Month, 2, 0, RecurrenceMonthBy.Day, DayOfMonth: 31);

        a.SameRuleAs(b).Should().BeTrue();
        a.SameRuleAs(c).Should().BeFalse();
    }

    [Fact]
    public void OccurrenceKey_uses_exact_date_for_week_and_year_month_for_month_or_year()
    {
        var weekly = new RecurrenceRule(RecurrenceUnit.Week, 1, RecurrenceRule.ToMask([1, 4]), RecurrenceMonthBy.Day);
        var monthly = RecurrenceRule.Monthly(15);
        var yearly = new RecurrenceRule(RecurrenceUnit.Year, 1, 0, RecurrenceMonthBy.Day, DayOfMonth: 15);

        weekly.OccurrenceKey(new DateOnly(2027, 1, 4)).Should().Be(new DateOnly(2027, 1, 4));
        weekly.OccurrenceKey(new DateOnly(2027, 1, 7)).Should().Be(new DateOnly(2027, 1, 7));

        monthly.OccurrenceKey(new DateOnly(2027, 1, 15)).Should().Be(new DateOnly(2027, 1, 1));
        monthly.OccurrenceKey(new DateOnly(2027, 1, 20)).Should().Be(new DateOnly(2027, 1, 1));

        yearly.OccurrenceKey(new DateOnly(2027, 3, 15)).Should().Be(new DateOnly(2027, 3, 1));
    }

    [Fact]
    public void IsPayslipCompatible_accepts_only_monthly_by_day_without_end()
    {
        RecurrenceRule.Monthly(5).IsPayslipCompatible.Should().BeTrue();
        new RecurrenceRule(RecurrenceUnit.Month, 2, 0, RecurrenceMonthBy.Day).IsPayslipCompatible.Should().BeFalse();
        new RecurrenceRule(RecurrenceUnit.Month, 1, 0, RecurrenceMonthBy.Weekday).IsPayslipCompatible.Should().BeFalse();
        new RecurrenceRule(RecurrenceUnit.Month, 1, 0, RecurrenceMonthBy.Day, Count: 6).IsPayslipCompatible.Should().BeFalse();
        new RecurrenceRule(RecurrenceUnit.Month, 1, 0, RecurrenceMonthBy.Day, EndDate: new DateOnly(2027, 12, 31)).IsPayslipCompatible.Should().BeFalse();
        new RecurrenceRule(RecurrenceUnit.Week, 1, RecurrenceRule.ToMask([5]), RecurrenceMonthBy.Day).IsPayslipCompatible.Should().BeFalse();
        new RecurrenceRule(RecurrenceUnit.Year, 1, 0, RecurrenceMonthBy.Day).IsPayslipCompatible.Should().BeFalse();
    }

    public sealed record VectorsFile(
        [property: JsonPropertyName("dates")] List<DatesCase> Dates,
        [property: JsonPropertyName("monthlyAmount")] List<MonthlyAmountCase> MonthlyAmount);

    public sealed record EndDto(string Kind, string? Date, int? Count);

    public sealed record RuleDto(
        string Unit,
        int Every,
        int[]? Weekdays,
        string? MonthBy,
        int? DayOfMonth,
        int? WeekOrdinal,
        EndDto? End);

    public sealed record DatesCase(string Name, RuleDto Rule, string Start, string To, string[] Expected, bool LongInterval);
    public sealed record MonthlyAmountCase(string Name, decimal Value, RuleDto Rule, string Start, int Year, decimal Expected);
}
