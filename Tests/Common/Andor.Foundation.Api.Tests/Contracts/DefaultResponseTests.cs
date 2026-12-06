using Andor.Foundation.Contracts.Results;

namespace Andor.Foundation.Api.Tests.Contracts;

public class DefaultResponseTests
{
    private sealed record Payload(int Number);

    [Fact]
    public void Parameterless_StartsEmpty()
    {
        var response = new DefaultResponse<Payload>();

        response.Data.Should().BeNull();
        response.TraceId.Should().BeEmpty();
        response.Errors.Should().BeEmpty();
        response.Warnings.Should().BeEmpty();
        response.Infos.Should().BeEmpty();
    }

    [Fact]
    public void WithData_KeepsIt()
    {
        new DefaultResponse<Payload>(new Payload(1)).Data.Should().Be(new Payload(1));
    }

    [Fact]
    public void WithErrorsAndTraceId_KeepsThem()
    {
        var response = new DefaultResponse<Payload>(new Payload(1), [new ErrorModel(1, "a"), new ErrorModel(2, "b")], "trace");

        response.Errors.Select(e => e.Message).Should().Equal("a", "b");
        response.TraceId.Should().Be("trace");
    }

    [Fact]
    public void WithASingleError_WrapsItInTheList()
    {
        var response = new DefaultResponse<Payload>(new Payload(1), new ErrorModel(3, "c"), "trace-2");

        response.Errors.Should().ContainSingle().Which.Message.Should().Be("c");
        response.TraceId.Should().Be("trace-2");
    }
}
