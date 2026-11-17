using Andor.Foundation.Domain;

namespace Andor.Communications.Domain.ValueObjects;

/// <summary>
/// The medium a notification is delivered through. Keys 1 and 3 match the former Partner keys
/// (InHouse SMTP and Push, which recorded an in-app inbox message), so existing template rows keep
/// their meaning; the former SendGrid key (2) was folded into <see cref="Email"/> by migration.
/// </summary>
public record NotificationChannel : Enumeration<int>
{
    private NotificationChannel(int key, string name) : base(key, name)
    {
    }

    public static readonly NotificationChannel Undefined = new(0, "undefined");
    public static readonly NotificationChannel Email = new(1, "email");
    public static readonly NotificationChannel Push = new(2, "push");
    public static readonly NotificationChannel InApp = new(3, "in_app");

    public static IReadOnlyList<NotificationChannel> Supported => [Email, Push, InApp];

    public static NotificationChannel? FromName(string? name)
        => Supported.FirstOrDefault(c => string.Equals(c.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static NotificationChannel? FromKey(int key)
        => Supported.FirstOrDefault(c => c.Key == key);
}
