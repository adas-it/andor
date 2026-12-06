using Andor.Communications.Domain.ValueObjects;

namespace Andor.Communications.Domain.Tests.ValueObjects;

public class EnumerationLookupTests
{
    [Theory]
    [InlineData(" EMAIL ", 1)]
    [InlineData("push", 2)]
    [InlineData("in_app", 3)]
    public void Channel_FromName_IgnoresCaseAndSpaces(string name, int key)
    {
        Assert.Equal(key, NotificationChannel.FromName(name)!.Key);
        Assert.Equal(NotificationChannel.FromName(name), NotificationChannel.FromKey(key));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("undefined")]
    [InlineData("fax")]
    public void Channel_FromName_ReturnsNullForUnsupportedNames(string? name)
    {
        Assert.Null(NotificationChannel.FromName(name));
    }

    [Fact]
    public void Channel_FromKey_ReturnsNullForUnknownKeys()
    {
        Assert.Null(NotificationChannel.FromKey(0));
        Assert.Null(NotificationChannel.FromKey(99));
    }

    [Fact]
    public void Category_FromKey_NeverReturnsUndefined()
    {
        Assert.Equal(NotificationCategory.Information, NotificationCategory.FromKey(1));
        Assert.Equal(NotificationCategory.Marketing, NotificationCategory.FromKey(2));
        Assert.Null(NotificationCategory.FromKey(0));
        Assert.Null(NotificationCategory.FromKey(7));
    }

    [Fact]
    public void Consents_HaveStableKeys()
    {
        Assert.Equal([0, 1, 2], new[] { Consents.Undefined.Key, Consents.Accepted.Key, Consents.Denied.Key });
    }
}
