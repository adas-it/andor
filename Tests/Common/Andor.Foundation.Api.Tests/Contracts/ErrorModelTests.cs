using Andor.Foundation.Contracts.Results;

namespace Andor.Foundation.Api.Tests.Contracts;

public class ErrorModelTests
{
    [Fact]
    public void Constructor_WithoutInnerMessage_LeavesItEmpty()
    {
        var error = new ErrorModel(7, "seven");

        error.Code.Value.Should().Be(7);
        error.Message.Should().Be("seven");
        error.InnerMessage.Should().BeEmpty();
    }

    [Fact]
    public void Constructor_WithInnerMessage_KeepsIt()
    {
        new ErrorModel(7, "seven", "detail").InnerMessage.Should().Be("detail");
    }

    [Fact]
    public void ChangeInnerMessage_UpdatesAndReturnsTheSameInstance()
    {
        var error = new ErrorModel(7, "seven");

        var returned = error.ChangeInnerMessage("why");

        returned.Should().BeSameAs(error);
        error.InnerMessage.Should().Be("why");
    }
}
