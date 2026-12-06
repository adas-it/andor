using Andor.Foundation.Contracts.Results;

namespace Andor.Foundation.Api.Tests.Contracts;

public class ApplicationErrorCodeTests
{
    [Fact]
    public void New_KeepsTheNumberAndPrintsIt()
    {
        var code = ApplicationErrorCode.New(123);

        code.Value.Should().Be(123);
        code.ToString().Should().Be("123");
    }

    [Fact]
    public void ImplicitConversions_GoBothWays()
    {
        ApplicationErrorCode code = 55;
        int number = code;

        number.Should().Be(55);
        code.Should().Be(ApplicationErrorCode.New(55));
    }

    [Fact]
    public void CompareTo_OrdersByNumber()
    {
        var low = ApplicationErrorCode.New(1);

        low.CompareTo(ApplicationErrorCode.New(2)).Should().BeNegative();
        low.CompareTo(ApplicationErrorCode.New(1)).Should().Be(0);
        ApplicationErrorCode.New(3).CompareTo(low).Should().BePositive();
        low.CompareTo(null).Should().BePositive();
    }
}
