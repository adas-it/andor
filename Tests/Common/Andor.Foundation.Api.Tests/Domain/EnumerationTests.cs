using Andor.Foundation.Domain;

namespace Andor.Foundation.Api.Tests.Domain;

public class EnumerationTests
{
    private sealed record Color : Enumeration<int>
    {
        public static readonly Color Red = new(1, "Red");
        public static readonly Color Green = new(2, "Green");

        private Color(int id, string name) : base(id, name) { }
    }

    [Fact]
    public void GetAll_ReturnsEveryPublicStaticMember()
    {
        var all = Enumeration<int>.GetAll<Color>();

        all.Should().Equal(Color.Red, Color.Green);
    }

    [Fact]
    public void GetByKey_ReturnsTheMemberWithThatKey()
    {
        var color = Enumeration<int>.GetByKey<Color>(2);

        color.Should().BeSameAs(Color.Green);
        color.Key.Should().Be(2);
        color.Name.Should().Be("Green");
    }

    [Fact]
    public void GetByKey_WithAnUnknownKey_Throws()
    {
        var act = () => Enumeration<int>.GetByKey<Color>(99);

        act.Should().Throw<InvalidOperationException>();
    }
}
