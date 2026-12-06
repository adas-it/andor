using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.ValueObjects;

/// <summary>The strongly typed identifiers all parse, convert and print the same way.</summary>
public class IdentifierTests
{
    private sealed record IdKit(
        string Name,
        Func<Guid> New,
        Func<Guid> Empty,
        Func<string, Guid> LoadText,
        Func<Guid, Guid> LoadGuid,
        Func<Guid, string> Print);

    private static readonly IdKit[] KitList =
    [
        new("MessageId", () => MessageId.New(), () => MessageId.Empty, s => MessageId.Load(s), g => MessageId.Load(g), g => MessageId.Load(g).ToString()),
        new("NotificationId", () => NotificationId.New(), () => NotificationId.Empty, s => NotificationId.Load(s), g => NotificationId.Load(g), g => NotificationId.Load(g).ToString()),
        new("NotificationDeliveryId", () => NotificationDeliveryId.New(), () => NotificationDeliveryId.Empty, s => NotificationDeliveryId.Load(s), g => NotificationDeliveryId.Load(g), g => NotificationDeliveryId.Load(g).ToString()),
        new("NotificationTemplateId", () => NotificationTemplateId.New(), () => NotificationTemplateId.Empty, s => NotificationTemplateId.Load(s), g => NotificationTemplateId.Load(g), g => NotificationTemplateId.Load(g).ToString()),
        new("NotificationTypeId", () => NotificationTypeId.New(), () => NotificationTypeId.Empty, s => NotificationTypeId.Load(s), g => NotificationTypeId.Load(g), g => NotificationTypeId.Load(g).ToString()),
        new("TemplateSelectionRuleId", () => TemplateSelectionRuleId.New(), () => TemplateSelectionRuleId.Empty, s => TemplateSelectionRuleId.Load(s), g => TemplateSelectionRuleId.Load(g), g => TemplateSelectionRuleId.Load(g).ToString()),
        new("RecipientId", () => RecipientId.New(), () => RecipientId.Empty, s => RecipientId.Load(s), g => RecipientId.Load(g), g => RecipientId.Load(g).ToString()),
    ];

    public static TheoryData<string> Names() => new(KitList.Select(k => k.Name));

    private static IdKit Kit(string name) => KitList.Single(k => k.Name == name);

    [Theory]
    [MemberData(nameof(Names))]
    public void New_CreatesADistinctNonEmptyValue_AndEmptyIsTheEmptyGuid(string name)
    {
        var kit = Kit(name);
        var first = kit.New();
        var second = kit.New();

        Assert.NotEqual(Guid.Empty, first);
        Assert.NotEqual(first, second);
        Assert.Equal(Guid.Empty, kit.Empty());
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Load_FromTextOrGuid_KeepsTheValue_AndPrintsItAsAGuid(string name)
    {
        var kit = Kit(name);
        var guid = Guid.NewGuid();

        Assert.Equal(guid, kit.LoadText(guid.ToString()));
        Assert.Equal(guid, kit.LoadGuid(guid));
        Assert.Equal(guid.ToString(), kit.Print(guid));
    }

    [Theory]
    [MemberData(nameof(Names))]
    public void Load_FromTextThatIsNotAGuid_Throws(string name)
    {
        var kit = Kit(name);

        var failure = Assert.Throws<ArgumentException>(() => kit.LoadText("not-a-guid"));

        Assert.Equal("value", failure.ParamName);
    }
}
