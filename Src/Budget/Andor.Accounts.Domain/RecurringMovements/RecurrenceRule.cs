namespace Andor.Accounts.Domain.RecurringMovements;

public enum RecurrenceUnit : byte
{
    Week = 0,
    Month = 1,
    Year = 2,
}

public enum RecurrenceMonthBy : byte
{
    Day = 0,
    Weekday = 1,
}

/// <summary>
/// Calendar repetition rule (pure value object, no clock). Matches <c>specs/repeticao-e-reserva/reference/repeat.ts</c>.
/// </summary>
public sealed record RecurrenceRule(
    RecurrenceUnit Unit,
    int Every,
    byte WeekdaysMask,
    RecurrenceMonthBy MonthBy,
    int? DayOfMonth = null,
    byte? WeekOrdinal = null,
    DateOnly? EndDate = null,
    int? Count = null)
{
    public const int MinEvery = 1;
    public const int MaxEvery = 99;
    public const int MinCount = 1;
    public const int MaxCount = 999;

    public static RecurrenceRule Monthly(int dayOfMonth)
        => new(RecurrenceUnit.Month, 1, 0, RecurrenceMonthBy.Day, dayOfMonth);

    public IReadOnlyList<int> Weekdays => Unit == RecurrenceUnit.Week ? FromMask(WeekdaysMask) : [];

    public bool IsLongInterval => Unit switch
    {
        RecurrenceUnit.Year => true,
        RecurrenceUnit.Month => Every > 1,
        RecurrenceUnit.Week => Every > 4,
        _ => false,
    };

    /// <summary>Payslips only support "every month, on day N" with no end.</summary>
    public bool IsPayslipCompatible
        => Unit == RecurrenceUnit.Month && Every == 1 && MonthBy == RecurrenceMonthBy.Day && EndDate is null && Count is null;

    /// <summary>
    /// Compares the rule fields (unit, every, weekdays, monthBy, endDate, count), ignoring anchors (dayOfMonth, weekOrdinal).
    /// </summary>
    public bool SameRuleAs(RecurrenceRule other)
        => Unit == other.Unit &&
           Every == other.Every &&
           (Unit != RecurrenceUnit.Week || WeekdaysMask == other.WeekdaysMask) &&
           (Unit != RecurrenceUnit.Month || MonthBy == other.MonthBy) &&
           EndDate == other.EndDate &&
           Count == other.Count;

    /// <summary>Occupancy key for deduplicating generated occurrences: exact date for week, year-month for month/year.</summary>
    public DateOnly OccurrenceKey(DateOnly date)
        => Unit == RecurrenceUnit.Week ? date : new DateOnly(date.Year, date.Month, 1);

    public static string UnitCode(RecurrenceUnit unit) => unit switch
    {
        RecurrenceUnit.Week => "week",
        RecurrenceUnit.Month => "month",
        RecurrenceUnit.Year => "year",
        _ => "month",
    };

    public static string MonthByCode(RecurrenceMonthBy monthBy) => monthBy switch
    {
        RecurrenceMonthBy.Weekday => "weekday",
        _ => "day",
    };

    public static bool TryParseUnit(string? value, out RecurrenceUnit unit)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "week":
                unit = RecurrenceUnit.Week;
                return true;
            case "month":
                unit = RecurrenceUnit.Month;
                return true;
            case "year":
                unit = RecurrenceUnit.Year;
                return true;
            default:
                unit = default;
                return false;
        }
    }

    public static bool TryParseMonthBy(string? value, out RecurrenceMonthBy monthBy)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            monthBy = RecurrenceMonthBy.Day;
            return true;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "day":
                monthBy = RecurrenceMonthBy.Day;
                return true;
            case "weekday":
                monthBy = RecurrenceMonthBy.Weekday;
                return true;
            default:
                monthBy = default;
                return false;
        }
    }

    public static bool TryCreate(
        string? unitText,
        int every,
        IEnumerable<int>? weekdays,
        string? monthByText,
        DateOnly? endDate,
        int? count,
        out RecurrenceRule? rule)
    {
        rule = null;
        if (!TryParseUnit(unitText, out var unit))
        {
            return false;
        }

        if (!TryParseMonthBy(monthByText, out var monthBy))
        {
            return false;
        }

        if (every < MinEvery || every > MaxEvery)
        {
            return false;
        }

        if (endDate is not null && count is not null)
        {
            return false;
        }

        if (count is < MinCount or > MaxCount)
        {
            return false;
        }

        byte mask = 0;
        if (unit == RecurrenceUnit.Week)
        {
            if (weekdays is null)
            {
                return false;
            }

            foreach (var day in weekdays)
            {
                if (day is < 0 or > 6)
                {
                    return false;
                }

                mask |= (byte)(1 << day);
            }

            if (mask == 0)
            {
                return false;
            }
        }

        var normalizedMonthBy = unit == RecurrenceUnit.Month ? monthBy : RecurrenceMonthBy.Day;
        rule = new RecurrenceRule(unit, every, mask, normalizedMonthBy, EndDate: endDate, Count: count);
        return true;
    }

    public static byte ToMask(IEnumerable<int>? weekdays)
    {
        byte mask = 0;
        if (weekdays is null)
        {
            return 0;
        }

        foreach (var day in weekdays.Where(d => d is >= 0 and <= 6))
        {
            mask |= (byte)(1 << day);
        }

        return mask;
    }

    public static int[] FromMask(byte mask)
    {
        if (mask == 0)
        {
            return [];
        }

        var result = new List<int>(7);
        for (var d = 0; d < 7; d++)
        {
            if ((mask & (1 << d)) != 0)
            {
                result.Add(d);
            }
        }

        return [.. result];
    }

    /// <summary>1..4 for 1st..4th occurrence of that weekday in the month, or 5 when it is the last.</summary>
    public static byte OrdinalOf(DateOnly d)
        => (byte)(d.Day + 7 > DateTime.DaysInMonth(d.Year, d.Month) ? 5 : (d.Day - 1) / 7 + 1);

    /// <summary>First occurrence of this rule on or after <paramref name="date"/>; null if none fits before <see cref="EndDate"/>.</summary>
    public DateOnly? FirstDateOnOrAfter(DateOnly date)
    {
        var probeEnd = Unit == RecurrenceUnit.Week
            ? date.AddDays(7 * Every + 7)
            : date.AddMonths(1);
        var dates = DatesUntil(date, probeEnd);
        return dates.Count > 0 ? dates[0] : null;
    }

    /// <summary>All occurrence dates from <paramref name="start"/> (inclusive) up to <paramref name="to"/> (inclusive).</summary>
    public IReadOnlyList<DateOnly> DatesUntil(DateOnly start, DateOnly to)
    {
        var stop = EndDate is { } ed && ed < to ? ed : to;
        if (stop < start)
        {
            return [];
        }

        var dates = new List<DateOnly>();

        if (Unit == RecurrenceUnit.Week)
        {
            var days = FromMask(WeekdaysMask)
                .OrderBy(d => (d + 6) % 7)
                .ToArray();
            if (days.Length == 0)
            {
                return dates;
            }

            var mondayOffset = ((int)start.DayOfWeek + 6) % 7;
            var monday = start.AddDays(-mondayOffset);
            var w = 0;
            while (true)
            {
                var weekMonday = monday.AddDays(w * 7 * Every);
                w++;
                if (weekMonday > stop)
                {
                    break;
                }

                foreach (var wd in days)
                {
                    var d = weekMonday.AddDays((wd + 6) % 7);
                    if (d < start)
                    {
                        continue;
                    }

                    if (d > stop)
                    {
                        return dates;
                    }

                    dates.Add(d);
                    if (Count is { } max && dates.Count >= max)
                    {
                        return dates;
                    }
                }
            }

            return dates;
        }

        if (Unit == RecurrenceUnit.Month)
        {
            var dayAnchor = DayOfMonth ?? start.Day;
            var weekday = (int)start.DayOfWeek;
            var ordinal = WeekOrdinal ?? OrdinalOf(start);

            var k = 0;
            while (true)
            {
                var totalMonths = (start.Month - 1) + (k * Every);
                k++;
                var year = start.Year + (totalMonths / 12);
                var month = (totalMonths % 12) + 1;
                var d = MonthBy == RecurrenceMonthBy.Weekday
                    ? NthWeekday(year, month, weekday, ordinal)
                    : new DateOnly(year, month, Math.Min(dayAnchor, DateTime.DaysInMonth(year, month)));

                if (d > stop)
                {
                    break;
                }

                if (d >= start)
                {
                    dates.Add(d);
                    if (Count is { } max && dates.Count >= max)
                    {
                        break;
                    }
                }
            }

            return dates;
        }

        // Year
        var yearDay = DayOfMonth ?? start.Day;
        var yStep = 0;
        while (true)
        {
            var year = start.Year + (yStep * Every);
            yStep++;
            var d = new DateOnly(year, start.Month, Math.Min(yearDay, DateTime.DaysInMonth(year, start.Month)));
            if (d > stop)
            {
                break;
            }

            if (d >= start)
            {
                dates.Add(d);
                if (Count is { } max && dates.Count >= max)
                {
                    break;
                }
            }
        }

        return dates;
    }

    /// <summary>Monthly equivalent amount rounded up to the cent (used for reserves and planning).</summary>
    public decimal MonthlyAmount(decimal value, DateOnly start, int year)
    {
        var cents = (long)Math.Round(value * 100m, MidpointRounding.AwayFromZero);
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);
        if (start > yearEnd)
        {
            return 0m;
        }

        if (EndDate is not null || Count is not null)
        {
            var inYear = DatesUntil(start, yearEnd).Count(d => d >= yearStart);
            return inYear == 0 ? 0m : CeilDiv(cents * inYear, 12L) / 100m;
        }

        if (Unit == RecurrenceUnit.Week)
        {
            var weekdayCount = FromMask(WeekdaysMask).Length;
            return CeilDiv(cents * weekdayCount * 52L, 12L * Every) / 100m;
        }

        return CeilDiv(cents, (long)Every * (Unit == RecurrenceUnit.Year ? 12L : 1L)) / 100m;
    }

    private static long CeilDiv(long n, long d) => (n + d - 1) / d;

    private static DateOnly NthWeekday(int year, int month, int weekday, byte ordinal)
    {
        var dim = DateTime.DaysInMonth(year, month);
        if (ordinal == 5)
        {
            var lastDow = (int)new DateOnly(year, month, dim).DayOfWeek;
            var offset = (lastDow - weekday + 7) % 7;
            return new DateOnly(year, month, dim - offset);
        }

        var firstDow = (int)new DateOnly(year, month, 1).DayOfWeek;
        var day = 1 + ((weekday - firstDow + 7) % 7) + ((ordinal - 1) * 7);
        return new DateOnly(year, month, Math.Min(day, dim));
    }
}
