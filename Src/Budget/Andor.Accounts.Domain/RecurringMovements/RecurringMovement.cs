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

    /// <summary>The payslip that started to repeat; the same for the recurrences of its income and deductions.</summary>
    public Guid? PayslipId { get; private set; }

    /// <summary>Day of the chosen date; short months use their last day.</summary>
    public int DayOfMonth { get; private set; }

    /// <summary>First day of the month of the movement that started it.</summary>
    public DateOnly StartMonth { get; private set; }

    /// <summary>Last month that still repeats (inclusive), once stopped.</summary>
    public DateOnly? EndMonth { get; private set; }

    public bool IsActive { get; private set; }
    public Guid CreatedByUserId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public Guid? UpdatedByUserId { get; private set; }
    public DateTime? UpdatedAt { get; private set; }

    protected RecurringMovement()
    {
    }

    public IReadOnlyList<RecurringLine> Lines => JsonSerializer.Deserialize<List<RecurringLine>>(LinesJson) ?? [];

    private static DateOnly MonthOf(DateTime date) => new(date.Year, date.Month, 1);

    public static RecurringMovement FromMovement(Guid id, FinancialMovement movement, Guid userId, DateTime utcNow)
    {
        var recurrence = new RecurringMovement
        {
            Id = id,
            AccountId = movement.AccountId.Value,
            StartMonth = MonthOf(movement.Date),
            PayslipId = movement.PayslipId,
            IsActive = true,
            CreatedByUserId = userId,
            CreatedAt = utcNow,
        };
        recurrence.CopyTemplate(movement);
        return recurrence;
    }

    private void CopyTemplate(FinancialMovement movement)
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
        DayOfMonth = movement.Date.Day;
    }

    /// <summary>
    /// The payslip of a month: derived, so the recurrences of one payslip generate movements linked to each other.
    /// </summary>
    public Guid? PayslipIn(DateOnly month)
        => PayslipId is { } series
            ? new Guid(SHA256.HashData(Encoding.ASCII.GetBytes($"{series:N}:{month.Year:D4}{month.Month:D2}")).AsSpan(0, 16))
            : null;

    /// <summary>"Este e os próximos": the template follows the edited movement.</summary>
    public void UpdateFrom(FinancialMovement movement, Guid userId, DateTime utcNow)
    {
        CopyTemplate(movement);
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
    /// Months that must have a movement on <paramref name="today"/>: from the month after the start (the start month is
    /// the original movement) and never before the current month, up to <see cref="MonthsAhead"/> months ahead.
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

        var last = current.AddMonths(MonthsAhead);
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
