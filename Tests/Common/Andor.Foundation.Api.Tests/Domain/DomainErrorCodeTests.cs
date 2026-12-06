using Andor.Domain.Common.ValuesObjects;

namespace Andor.Foundation.Api.Tests.Domain;

public class DomainErrorCodeTests
{
    [Fact]
    public void New_ConvertsBackToTheSameNumberAndPrintsIt()
    {
        var code = DomainErrorCode.New(42);

        int number = code;

        number.Should().Be(42);
        code.ToString().Should().Be("42");
    }

    [Fact]
    public void Codes_WithTheSameNumber_AreEqual()
    {
        DomainErrorCode.New(7).Should().Be(DomainErrorCode.New(7));
        DomainErrorCode.New(7).Should().NotBe(DomainErrorCode.New(8));
    }

    [Fact]
    public void CommonErrorCodes_HaveTheirDocumentedNumbers()
    {
        ((int)CommonErrorCodes.General).Should().Be(1_000);
        ((int)CommonErrorCodes.Internal).Should().Be(1_001);
        ((int)CommonErrorCodes.Validation).Should().Be(1_002);
    }
}
