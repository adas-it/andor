using System.Text.Json;
using Andor.Foundation.Contracts.Results;

namespace Andor.Foundation.Api.Tests.Contracts;

public class ErrorCodeConverterTests
{
    private static JsonSerializerOptions Options()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new ErrorCodeConverter());
        return options;
    }

    [Fact]
    public void Write_EmitsThePlainNumber()
    {
        JsonSerializer.Serialize(ApplicationErrorCode.New(10_003), Options()).Should().Be("10003");
    }

    [Fact]
    public void Read_FromANumber_GivesTheCode()
    {
        var code = JsonSerializer.Deserialize<ApplicationErrorCode>("10005", Options());

        Assert.NotNull(code);
        code.Value.Should().Be(10_005);
    }

    [Fact]
    public void Read_FromAnObjectWithAValueProperty_GivesTheCode()
    {
        var code = JsonSerializer.Deserialize<ApplicationErrorCode>("""{"value":42}""", Options());

        Assert.NotNull(code);
        code.Value.Should().Be(42);
    }

    [Fact]
    public void Read_FromAString_Throws()
    {
        var act = () => JsonSerializer.Deserialize<ApplicationErrorCode>("\"abc\"", Options());

        act.Should().Throw<JsonException>();
    }
}
