namespace Andor.Tasks.Domain;

/// <summary>
/// "Remind me": how long before the due date, at what local time, and what the notice says. Without <see cref="Text"/>
/// the notice carries the task's title. The time zone is kept so that a repeating reminder stays at the same local time
/// when the clocks change.
/// </summary>
public sealed record TaskReminder(int DaysBefore, TimeOnly Time, string TimeZone, string? Text = null)
{
    public const int MaxDaysBefore = 60;
    public const int TextMaxLength = 200;
    public const int TimeZoneMaxLength = 64;

    public bool HasValidTimeZone => TimeZone.Length <= TimeZoneMaxLength && TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out _);

    public TaskReminder Normalized()
        => this with
        {
            Time = new TimeOnly(Time.Hour, Time.Minute),
            TimeZone = (TimeZone ?? string.Empty).Trim(),
            Text = string.IsNullOrWhiteSpace(Text) ? null : Text.Trim(),
        };

    /// <summary>The instant (UTC) of the reminder for a due date. A local time skipped by the clock change moves one hour on.</summary>
    public DateTime InstantFor(DateOnly dueDate)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
        var local = dueDate.AddDays(-DaysBefore).ToDateTime(Time, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(zone.IsInvalidTime(local) ? local.AddHours(1) : local, zone);
    }
}
