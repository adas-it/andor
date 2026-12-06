using Andor.Foundation.Contracts.Results;

namespace Andor.Foundation.Api.Tests.Contracts;

public class ApplicationResultTests
{
    private sealed record Payload(string Text);

    private static ErrorModel Error(int code) => new(code, $"error {code}");

    [Fact]
    public void Success_WithData_CarriesItWithoutErrors()
    {
        var payload = new Payload("ok");

        var result = ApplicationResult<Payload>.Success(Data: payload);

        result.IsSuccess.Should().BeTrue();
        result.IsFailure.Should().BeFalse();
        result.Data.Should().BeSameAs(payload);
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Success_KeepsWarningsAndInfos()
    {
        var result = ApplicationResult<Payload>.Success([Error(1)], [Error(2)]);

        result.Warnings.Should().ContainSingle().Which.Code.Value.Should().Be(1);
        result.Infos.Should().ContainSingle().Which.Code.Value.Should().Be(2);
        result.Data.Should().BeNull();
    }

    [Fact]
    public void Failure_WithErrors_IsAFailureWithAllParts()
    {
        var payload = new Payload("partial");

        var result = ApplicationResult<Payload>.Failure([Error(1)], [Error(2)], [Error(3)], payload);

        result.IsFailure.Should().BeTrue();
        result.Errors.Should().ContainSingle().Which.Code.Value.Should().Be(1);
        result.Warnings.Should().ContainSingle().Which.Code.Value.Should().Be(2);
        result.Infos.Should().ContainSingle().Which.Code.Value.Should().Be(3);
        result.Data.Should().BeSameAs(payload);
    }

    [Fact]
    public void ImplicitConversion_FromTheData_IsASuccess()
    {
        ApplicationResult<Payload> result = new Payload("x");

        result.IsSuccess.Should().BeTrue();
        result.Data.Should().Be(new Payload("x"));
    }

    [Fact]
    public void AddError_MakesTheResultAFailureAndReturnsTheSameInstance()
    {
        var result = ApplicationResult<Payload>.Success();

        var returned = result.AddError(Error(10));

        returned.Should().BeSameAs(result);
        result.IsFailure.Should().BeTrue();
        result.Errors.Should().ContainSingle();
    }

    [Fact]
    public void AddErrors_AppendsEachOne()
    {
        var result = ApplicationResult<Payload>.Success().AddErrors([Error(1), Error(2)]);

        result.Errors.Select(e => e.Code.Value).Should().Equal(1, 2);
    }

    [Fact]
    public void AddWarnings_AndAddInfos_DoNotMakeItAFailure()
    {
        var result = ApplicationResult<Payload>.Success().AddWarnings(Error(5)).AddInfos(Error(6));

        result.IsSuccess.Should().BeTrue();
        result.Warnings.Should().ContainSingle().Which.Code.Value.Should().Be(5);
        result.Infos.Should().ContainSingle().Which.Code.Value.Should().Be(6);
    }

    [Fact]
    public void SetData_ReplacesTheData()
    {
        var result = ApplicationResult<Payload>.Success().SetData(new Payload("later"));

        result.Data.Should().Be(new Payload("later"));
    }

    [Fact]
    public void Errors_ReturnsASnapshot()
    {
        var result = ApplicationResult<Payload>.Success();
        var before = result.Errors;

        result.AddError(Error(1));

        before.Should().BeEmpty();
        result.Errors.Should().HaveCount(1);
    }
}
