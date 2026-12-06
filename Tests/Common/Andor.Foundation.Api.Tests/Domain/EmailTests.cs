using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Api.Tests.Domain;

public class EmailTests
{
    [Fact]
    public void Constructor_WithAValidAddress_KeepsIt()
    {
        var email = new Email("someone@example.com");

        email.Value.Should().Be("someone@example.com");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithBlankText_Throws(string value)
    {
        var act = () => new Email(value);

        act.Should().Throw<ArgumentException>().WithMessage("*null or empty*");
    }

    [Theory]
    [InlineData("no-at-sign.example.com")]
    [InlineData("two@@example.com")]
    [InlineData("missing@dot")]
    [InlineData("with space@example.com")]
    public void Constructor_WithAMalformedAddress_Throws(string value)
    {
        var act = () => new Email(value);

        act.Should().Throw<ArgumentException>().WithMessage("*Invalid email format*");
    }

    [Fact]
    public void Empty_HasAnEmptyValue()
    {
        Email.Empty.Value.Should().BeEmpty();
    }

    [Fact]
    public void ImplicitConversions_GoBothWays()
    {
        Email email = "a@b.co";
        string text = email;

        text.Should().Be("a@b.co");
    }
}
