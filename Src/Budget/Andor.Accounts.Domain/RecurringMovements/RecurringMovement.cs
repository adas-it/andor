using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Andor.Accounts.Domain.FinancialMovements;

namespace Andor.Accounts.Domain.RecurringMovements;

public sealed record RecurringLine(Guid SubCategoryId, decimal Value, string? Description);

/// <summary>
/// "Repeat every month": the template of a movement (name, value, subcategory or lines, method, card, description) and
/// the day of the month. The daily job keeps the planned movements of the next <see cref="MonthsAhead"/> months; each
/// one is a normal movement with <c>RecurrenceId</c> = this id.
/// </summary>
public class RecurringMovement
{
    public const int MonthsAhead = 3;

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public decimal Value { get; private set; }
    public Guid? SubCategoryId { get; private set; }
    public string LinesJson { get; private set; } = "[]";
    public Guid PaymentMethodId { get; private set; }
    public Guid? InvoiceCardId { get; private set; }

    /// <summary>Each planned movement of the recurrence is realized by itself on its date.</summary>
    public bool AutoRealize { get; private set; }

    public decimal? DiscountValue { get; private set; }
    public DiscountKind? DiscountKind { get; private set; }

    /// <summary>Cashback only: days after the occurrence date when the cashback arrives.</summary>
    public int? DiscountOffsetDays { get; private set; }

    /// <summary>Cashback only: lands on the card invoice instead of the account balance.</summary>
    public bool CashbackOnInvoice { get; private set; }

    /// <summary>The payslip that started to repeat; the same for the recurrences of its income and deductions.</summary>
    public Guid? PayslipId { get; private set; }

    /// <summary>Day of the chosen date; short months use their last day.</summary>
    public int DayOfMonth { get; private set; }

    /// <summary>First day of the month of the movement that started it.</summary>
    public DateOnly StartMonth { get; private set; }

    /// <summary>Last month that still repeats (inclusive), once stopped.</summary>
    public DateOnly? EndMonth { get; private set; }

    public RecurrenceUnit RepeatUnit { get; private set; } = RecurrenceUnit.Month;
    public int RepeatEvery { get; private set; } = 1;
    public byte RepeatWeekdays { get; private set; }
    public RecurrenceMonthBy RepeatMonthBy { get; private set; } = RecurrenceMonthBy.Day;
    public byte? RepeatWeekOrdinal { get; private set; }
    public DateOnly? StartDate { get; private set; }
    public DateOnly? EndDate { get; private set; }
    public int? MaxCount { get; private set; }

    public bool IsActive { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    protected RecurringMovement()
    {
    }

    public IReadOnlyList<RecurringLine> Lines => JsonSerializer.Deserialize<List<RecurringLine>>(LinesJson) ?? [];

    /// <summary>Start date of the series; old rows without <see cref="StartDate"/> use <see cref="StartMonth"/> + <see cref="DayOfMonth"/>.</summary>
    public DateOnly EffectiveStartDate
        => StartDate ?? new DateOnly(StartMonth.Year, StartMonth.Month,
            Math.Min(DayOfMonth, DateTime.DaysInMonth(StartMonth.Year, StartMonth.Month)));

    public RecurrenceRule Rule
        => new(
            RepeatUnit,
            RepeatEvery > 0 ? RepeatEvery : 1,
            RepeatUnit == RecurrenceUnit.Week ? RepeatWeekdays : (byte)0,
            RepeatUnit == RecurrenceUnit.Month ? RepeatMonthBy : RecurrenceMonthBy.Day,
            RepeatUnit == RecurrenceUnit.Week || (RepeatUnit == RecurrenceUnit.Month && RepeatMonthBy == RecurrenceMonthBy.Weekday)
                ? null
                : DayOfMonth,
            RepeatUnit == RecurrenceUnit.Month && RepeatMonthBy == RecurrenceMonthBy.Weekday
                ? RepeatWeekOrdinal ?? RecurrenceRule.OrdinalOf(EffectiveStartDate)
                : null,
            EndDate,
            MaxCount);

    private static DateOnly MonthOf(DateTime date) => new(date.Year, date.Month, 1);

    /// <param name="payslipSeries">
    /// A line that joins a payslip that already repeats: the <see cref="PayslipId"/> of its other recurrences, so the next
    /// months stay one payslip.
    /// </param>
    public static RecurringMovement FromMovement(Guid id, FinancialMovement movement, Guid userId, DateTime utcNow, RecurrenceRule? rule = null,
        Guid? payslipSeries = null)
    {
        var startDate = DateOnly.FromDateTime(movement.Date);
        var effectiveRule = rule ?? RecurrenceRule.Monthly(startDate.Day);
        var recurrence = new RecurringMovement
        {
            Id = id,
            AccountId = movement.AccountId.Value,
            StartMonth = MonthOf(movement.Date),
            StartDate = startDate,
            PayslipId = payslipSeries ?? movement.PayslipId,
            IsActive = true,
            CreatedByUserId = userId,
            CreatedAt = utcNow,
            RepeatUnit = effectiveRule.Unit,
            RepeatEvery = effectiveRule.Every,
            RepeatWeekdays = effectiveRule.Unit == RecurrenceUnit.Week ? effectiveRule.WeekdaysMask : (byte)0,
            RepeatMonthBy = effectiveRule.Unit == RecurrenceUnit.Month ? effectiveRule.MonthBy : RecurrenceMonthBy.Day,
            RepeatWeekOrdinal = effectiveRule.Unit == RecurrenceUnit.Month && effectiveRule.MonthBy == RecurrenceMonthBy.Weekday
                ? effectiveRule.WeekOrdinal ?? RecurrenceRule.OrdinalOf(startDate)
                : null,
            EndDate = effectiveRule.EndDate,
            EndMonth = effectiveRule.EndDate is { } ed ? new DateOnly(ed.Year, ed.Month, 1) : null,
            MaxCount = effectiveRule.Count,
        };
        recurrence.CopyTemplate(movement, keepDayAnchor: false);
        if (effectiveRule.DayOfMonth is { } anchorDay)
        {
            recurrence.DayOfMonth = anchorDay;
        }

        return recurrence;
    }

    private void CopyTemplate(FinancialMovement movement, bool keepDayAnchor)
    {
        Name = movement.Name;
        Description = movement.Description;
        Value = movement.Value;
        SubCategoryId = movement.SubCategoryId?.Value;
        LinesJson = JsonSerializer.Serialize(movement.Lines
            .OrderBy(l => l.Order)
            .Select(l => new RecurringLine(l.SubCategoryId.Value, l.Value, l.Description))
            .ToList());
        PaymentMethodId = movement.PaymentMethodId.Value;
        InvoiceCardId = movement.InvoiceCardId?.Value;
        AutoRealize = movement.AutoRealize;
        if (movement.Discount is { } discount)
        {
            DiscountValue = discount.Value;
            DiscountKind = discount.Kind;
            DiscountOffsetDays = discount.Kind == FinancialMovements.DiscountKind.Cashback && discount.ExpectedAt is { } expectedAt
                ? Math.Max(0, expectedAt.DayNumber - DateOnly.FromDateTime(movement.Date).DayNumber)
                : null;
            CashbackOnInvoice = discount.Kind == FinancialMovements.DiscountKind.Cashback && discount.OnInvoice;
        }
        else
        {
            DiscountValue = null;
            DiscountKind = null;
            DiscountOffsetDays = null;
            CashbackOnInvoice = false;
        }

        if (!keepDayAnchor)
        {
            DayOfMonth = movement.Date.Day;
        }
    }

    /// <summary>The discount of an occurrence on <paramref name="occurrenceDate"/>; null when this recurrence has none.</summary>
    public MovementDiscount? DiscountFor(DateOnly occurrenceDate)
        => DiscountValue is { } value && DiscountKind is { } kind
            ? new MovementDiscount(
                value,
                kind,
                kind == FinancialMovements.DiscountKind.Cashback ? occurrenceDate.AddDays(Math.Max(0, DiscountOffsetDays ?? 0)) : null,
                kind == FinancialMovements.DiscountKind.Cashback && CashbackOnInvoice)
            : null;

    /// <summary>
    /// The payslip of a month: derived, so the recurrences of one payslip generate movements linked to each other.
    /// </summary>
    public Guid? PayslipIn(DateOnly month)
        => PayslipId is { } series
            ? new Guid(SHA256.HashData(Encoding.ASCII.GetBytes($"{series:N}:{month.Year:D4}{month.Month:D2}")).AsSpan(0, 16))
            : null;

    /// <summary>"Este e os próximos": the template follows the edited movement.</summary>
    public void UpdateFrom(FinancialMovement movement, Guid userId, DateTime utcNow, bool keepDayAnchor = false)
    {
        CopyTemplate(movement, keepDayAnchor);
        UpdatedByUserId = userId;
        UpdatedAt = utcNow;
    }

    /// <summary>Whether its movements use any of the subcategories or the payment method.</summary>
    public bool Uses(IReadOnlySet<Guid> subCategoryIds, Guid? paymentMethodId)
        => (SubCategoryId is { } sub && subCategoryIds.Contains(sub)) || Lines.Any(l => subCategoryIds.Contains(l.SubCategoryId)) ||
           (paymentMethodId is { } method && (PaymentMethodId == method || InvoiceCardId == method));

    /// <summary>Stops repeating after <paramref name="lastMonth"/> (that month's movement stays).</summary>
    public void Stop(DateTime lastMonth, Guid userId, DateTime utcNow)
    {
        IsActive = false;
        EndMonth = MonthOf(lastMonth);
        EndDate = DateOnly.FromDateTime(lastMonth);
        UpdatedByUserId = userId;
        UpdatedAt = utcNow;
    }

    /// <summary>Stops repeating strictly before <paramref name="occurrenceDate"/> (used for new series and delete-following).</summary>
    public void StopBefore(DateOnly occurrenceDate, Guid userId, DateTime utcNow)
    {
        IsActive = false;
        var lastAllowed = occurrenceDate.AddDays(-1);
        EndDate = lastAllowed;
        EndMonth = new DateOnly(lastAllowed.Year, lastAllowed.Month, 1);
        UpdatedByUserId = userId;
        UpdatedAt = utcNow;
    }

    /// <summary>The date of the movement of <paramref name="month"/>: the day, or the last day of a short month.</summary>
    public DateTime DateIn(DateOnly month)
    {
        var day = Math.Min(DayOfMonth, DateTime.DaysInMonth(month.Year, month.Month));
        return new DateTime(month.Year, month.Month, day, 12, 0, 0, DateTimeKind.Utc);
    }

    /// <summary>
    /// Inclusive end date of the generation horizon on <paramref name="today"/>:
    /// open-ended monthly/weekly rules generate through the end of <paramref name="today"/>'s year (at least
    /// <see cref="MonthsAhead"/> months ahead), while rules with longer intervals (yearly, bi-monthly, quarterly,
    /// semi-annual, etc.), weekday-of-month, or explicit bounds generate through the end of the following year
    /// (and multi-year rules advance by up to 5 years so the next occurrence is always created).
    /// </summary>
    public DateOnly HorizonEnd(DateOnly today)
    {
        var currentMonthStart = new DateOnly(today.Year, today.Month, 1);
        var minAheadMonth = currentMonthStart.AddMonths(MonthsAhead);
        var minAheadEnd = new DateOnly(minAheadMonth.Year, minAheadMonth.Month, DateTime.DaysInMonth(minAheadMonth.Year, minAheadMonth.Month));

        var targetYear = UsesNextYearHorizon()
            ? today.Year + (Rule.Unit == RecurrenceUnit.Year ? Math.Min(Math.Max(1, Rule.Every), 5) : 1)
            : today.Year;

        var yearEnd = new DateOnly(targetYear, 12, 31);
        return yearEnd > minAheadEnd ? yearEnd : minAheadEnd;
    }

    private bool UsesNextYearHorizon()
        => Rule.IsLongInterval
           || Rule.MonthBy == RecurrenceMonthBy.Weekday
           || Rule.EndDate is not null
           || Rule.Count is not null;

    /// <summary>
    /// Occurrence dates that must exist on <paramref name="today"/>: from after the first occurrence (the person's
    /// original movement) and never before the first day of the current month, up to <see cref="HorizonEnd"/>.
    /// </summary>
    public IReadOnlyList<DateOnly> DatesDue(DateOnly today)
    {
        if (!IsActive)
        {
            return [];
        }

        var currentMonthStart = new DateOnly(today.Year, today.Month, 1);
        var horizonEnd = HorizonEnd(today);
        var start = EffectiveStartDate;
        var all = Rule.DatesUntil(start, horizonEnd);
        if (all.Count <= 1)
        {
            return [];
        }

        // Leave out the first occurrence (index 0, the person's movement) and those before the first day of the current month.
        var result = new List<DateOnly>(all.Count - 1);
        for (var i = 1; i < all.Count; i++)
        {
            if (all[i] >= currentMonthStart)
            {
                result.Add(all[i]);
            }
        }

        return result;
    }

    /// <summary>
    /// Months that must have a movement on <paramref name="today"/>: from the month after the start (the start month is
    /// the original movement) and never before the current month, through the end of the year (or at least
    /// <see cref="MonthsAhead"/> months ahead).
    /// </summary>
    public IReadOnlyList<DateOnly> MonthsDue(DateOnly today)
    {
        if (!IsActive)
        {
            return [];
        }

        var current = new DateOnly(today.Year, today.Month, 1);
        var first = StartMonth.AddMonths(1);
        if (first < current)
        {
            first = current;
        }

        var yearEndMonth = new DateOnly(today.Year, 12, 1);
        var minAhead = current.AddMonths(MonthsAhead);
        var last = yearEndMonth > minAhead ? yearEndMonth : minAhead;
        if (EndMonth is { } end && end < last)
        {
            last = end;
        }

        var months = new List<DateOnly>();
        for (var month = first; month <= last; month = month.AddMonths(1))
        {
            months.Add(month);
        }

        return months;
    }
}
