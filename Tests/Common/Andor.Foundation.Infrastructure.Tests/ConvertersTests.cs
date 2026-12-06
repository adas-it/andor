using Andor.Foundation.Domain.ValuesObjects;
using Value = Andor.Foundation.Domain.ValuesObjects.Value;

namespace Andor.Foundation.Infrastructure.Tests;

public class ConvertersTests
{
    [Fact]
    public void NameConverter_ShouldRoundTrip()
    {
        var converter = Converters.GetNameConverter();

        converter.ConvertToProvider(new Name("Groceries")).Should().Be("Groceries");
        converter.ConvertFromProvider("Groceries").Should().Be(new Name("Groceries"));
        converter.ConvertFromProvider(string.Empty).Should().Be(Name.Empty);
    }

    [Fact]
    public void DescriptionConverter_ShouldRoundTrip()
    {
        var converter = Converters.GetDescriptionConverter();

        converter.ConvertToProvider(new Description("Monthly groceries")).Should().Be("Monthly groceries");
        converter.ConvertFromProvider("Monthly groceries").Should().Be(new Description("Monthly groceries"));
        converter.ConvertFromProvider(string.Empty).Should().Be(Description.Empty);
    }

    [Fact]
    public void ValueConverter_ShouldRoundTrip()
    {
        var converter = Converters.GetValueConverter();

        converter.ConvertToProvider(new Value("42")).Should().Be("42");
        converter.ConvertFromProvider("42").Should().Be(new Value("42"));
        converter.ConvertFromProvider(string.Empty).Should().Be(Value.Empty);
    }

    [Fact]
    public void EmailConverter_ShouldRoundTrip()
    {
        var converter = Converters.GetEmailConverter();

        converter.ConvertToProvider(new Email("ana@example.test")).Should().Be("ana@example.test");
        converter.ConvertFromProvider("ana@example.test").Should().Be(new Email("ana@example.test"));
        converter.ConvertFromProvider(string.Empty).Should().Be(Email.Empty);
    }

    [Fact]
    public void NullableDescriptionConverter_ShouldRoundTripAndKeepNullAsNull()
    {
        var converter = Converters.GetNullableDescriptionConverter();

        converter.ConvertToProvider(new Description("Monthly groceries")).Should().Be("Monthly groceries");
        converter.ConvertToProvider(null).Should().BeNull();
        converter.ConvertFromProvider("Monthly groceries").Should().Be(new Description("Monthly groceries"));
        converter.ConvertFromProvider(string.Empty).Should().Be(Description.Empty);
    }

    [Fact]
    public void NullableEmailConverter_ShouldRoundTripAndKeepNullAsNull()
    {
        var converter = Converters.GetNullableEmailConverter();

        converter.ConvertToProvider(new Email("ana@example.test")).Should().Be("ana@example.test");
        converter.ConvertToProvider(null).Should().BeNull();
        converter.ConvertFromProvider("ana@example.test").Should().Be(new Email("ana@example.test"));
        converter.ConvertFromProvider(string.Empty).Should().Be(Email.Empty);
    }

    [Fact]
    public void NullableConverters_ConvertToProviderExpression_ShouldMapNullModelValueToNull()
    {
        var description = Converters.GetNullableDescriptionConverter().ConvertToProviderExpression.Compile();
        var email = Converters.GetNullableEmailConverter().ConvertToProviderExpression.Compile();

        description(null).Should().BeNull();
        email(null).Should().BeNull();
    }
}
