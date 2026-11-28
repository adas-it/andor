using Andor.Communications.Domain.Errors;
using Andor.Communications.Domain.ValueObjects;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Communications.Domain.NotificationTypes;

/// <summary>
/// A real rule: a condition that selects a template variant instead of the default one. Today the
/// only condition is a recurring yearly date window (e.g. 25 Oct – 1 Nov selects "halloween"); the
/// window may wrap around the end of the year. A null <see cref="Channel"/> applies to every channel.
/// </summary>
public class TemplateSelectionRule : Entity<TemplateSelectionRuleId>
{
    public const int NameMaxLength = 70;

    public NotificationTypeId NotificationTypeId { get; private set; }
    public NotificationType? NotificationType { get; private set; }
    public string Name { get; private set; }
    public string Variant { get; private set; }
    public NotificationChannel? Channel { get; private set; }
    public int StartMonth { get; private set; }
    public int StartDay { get; private set; }
    public int EndMonth { get; private set; }
    public int EndDay { get; private set; }
    public int Priority { get; private set; }
    public bool Enabled { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private TemplateSelectionRule()
    {
        Name = string.Empty;
        Variant = string.Empty;
    }

    private TemplateSelectionRule(TemplateSelectionRuleId id, NotificationTypeId notificationTypeId, DateTime createdAt)
    {
        Id = id;
        NotificationTypeId = notificationTypeId;
        CreatedAt = createdAt;
        Name = string.Empty;
        Variant = string.Empty;
    }

    public static (DomainResult, TemplateSelectionRule?) New(
        NotificationTypeId notificationTypeId,
        string name,
        string variant,
        NotificationChannel? channel,
        int startMonth,
        int startDay,
        int endMonth,
        int endDay,
        int priority,
        bool enabled)
    {
        var entity = new TemplateSelectionRule(TemplateSelectionRuleId.New(), notificationTypeId, DateTime.UtcNow);

        var result = entity.Change(name, variant, channel, startMonth, startDay, endMonth, endDay, priority, enabled);

        return result.IsFailure ? (result, null) : (result, entity);
    }

    internal DomainResult Change(
        string name,
        string variant,
        NotificationChannel? channel,
        int startMonth,
        int startDay,
        int endMonth,
        int endDay,
        int priority,
        bool enabled)
    {
        var errors = new List<Notification>();

        void Add(Notification? n)
        {
            if (n is not null)
            {
                errors.Add(n);
            }
        }

        name = (name ?? string.Empty).Trim();
        var normalizedVariant = NotificationTemplate.NormalizeVariant(variant);

        Add(name.NotNullOrEmptyOrWhiteSpace());
        Add(name.BetweenLength(2, NameMaxLength));
        Add(normalizedVariant.BetweenLength(2, NotificationTemplate.VariantMaxLength));

        if (channel is not null && !NotificationChannel.Supported.Contains(channel))
        {
            errors.Add(new Notification(nameof(Channel), "Channel is not supported.",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        if (!IsValidDay(startMonth, startDay))
        {
            errors.Add(new Notification(nameof(StartDay), "Start month/day is not a valid calendar date.",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        if (!IsValidDay(endMonth, endDay))
        {
            errors.Add(new Notification(nameof(EndDay), "End month/day is not a valid calendar date.",
                CommunicationsErrorCodes.NotificationTypeValidation));
        }

        if (errors.Count != 0)
        {
            return DomainResult.Failure(errors: errors);
        }

        Name = name;
        Variant = normalizedVariant;
        Channel = channel;
        StartMonth = startMonth;
        StartDay = startDay;
        EndMonth = endMonth;
        EndDay = endDay;
        Priority = priority;
        Enabled = enabled;

        return DomainResult.Success();
    }

    public bool AppliesTo(NotificationChannel channel, DateTime utcNow)
    {
        if (!Enabled || (Channel is not null && Channel != channel))
        {
            return false;
        }

        var today = (utcNow.Month * 100) + utcNow.Day;
        var start = (StartMonth * 100) + StartDay;
        var end = (EndMonth * 100) + EndDay;

        return start <= end
            ? today >= start && today <= end
            : today >= start || today <= end;
    }

    // February 29 is accepted so a leap-day window can be expressed.
    private static bool IsValidDay(int month, int day)
        => month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(2024, month);
}
