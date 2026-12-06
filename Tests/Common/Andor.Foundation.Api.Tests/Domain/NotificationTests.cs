using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Api.Tests.Domain;

public class NotificationTests
{
    [Fact]
    public void Constructor_WithFieldName_KeepsAllParts()
    {
        var notification = new Notification("Name", "Name is required", CommonErrorCodes.Validation);

        notification.FieldName.Should().Be("Name");
        notification.Message.Should().Be("Name is required");
        notification.Error.Should().Be(CommonErrorCodes.Validation);
    }

    [Fact]
    public void Constructor_WithoutFieldName_LeavesItEmpty()
    {
        var notification = new Notification("Something failed", CommonErrorCodes.General);

        notification.FieldName.Should().BeEmpty();
        notification.Message.Should().Be("Something failed");
        notification.Error.Should().Be(CommonErrorCodes.General);
    }

    [Fact]
    public void ToString_ShowsTheErrorCodeAndTheMessage()
    {
        var notification = new Notification("f", "broken", CommonErrorCodes.Internal);

        notification.ToString().Should().Be("1001: Message - broken");
    }

    [Fact]
    public void Notifications_WithTheSameContent_AreEqual()
    {
        var first = new Notification("f", "m", CommonErrorCodes.Validation);
        var second = new Notification("f", "m", CommonErrorCodes.Validation);

        first.Should().Be(second);
        first.Should().NotBe(new Notification("f", "other", CommonErrorCodes.Validation));
    }
}
