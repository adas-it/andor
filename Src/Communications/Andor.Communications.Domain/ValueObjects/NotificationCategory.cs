using Andor.Foundation.Domain;

namespace Andor.Communications.Domain.ValueObjects;

/// <summary>
/// Category of a notification type. Marketing notifications are only sent to recipients who opted in.
/// </summary>
public record NotificationCategory : Enumeration<int>
{
    private NotificationCategory(int id, string name) : base(id, name)
    {
    }

    public static readonly NotificationCategory Undefined = new(0, nameof(Undefined));
    public static readonly NotificationCategory Information = new(1, nameof(Information));
    public static readonly NotificationCategory Marketing = new(2, nameof(Marketing));

    public static NotificationCategory? FromKey(int key)
        => GetAll<NotificationCategory>().FirstOrDefault(c => c.Key == key && c.Key != 0);
}
