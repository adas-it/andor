using System.Diagnostics;
using Andor.Foundation.Contracts.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Andor.Foundation.Api.Tests.Api;

public class BaseControllerTests
{
    private sealed record Payload(string Text);

    private sealed class Probe : BaseController
    {
        public IActionResult Plain(ApplicationResult<Payload> response) => Result(response);

        public IActionResult WithFlag(ApplicationResult<Payload>? response, bool treatEmptyAsNotFound)
            => Result(response, treatEmptyAsNotFound);

        public static ApplicationResult<Payload> Check(Guid? id) => IdIsNullOrEmpty<Payload>(id);
    }

    [Fact]
    public void Result_WithData_AnswersOkWithTheEnvelope()
    {
        var response = ApplicationResult<Payload>.Success([new ErrorModel(1, "warn")], [new ErrorModel(2, "info")], new Payload("hi"));

        var result = new Probe().Plain(response);

        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var body = ok.Value.Should().BeOfType<DefaultResponse<Payload>>().Subject;
        body.Data.Should().Be(new Payload("hi"));
        body.Warnings.Should().ContainSingle().Which.Code.Value.Should().Be(1);
        body.Infos.Should().ContainSingle().Which.Code.Value.Should().Be(2);
        body.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Result_WithErrors_AnswersBadRequestWithThemEvenWhenThereIsData()
    {
        var response = ApplicationResult<Payload>.Failure([new ErrorModel(7, "bad")], Data: new Payload("partial"));

        var result = new Probe().Plain(response);

        var bad = result.Should().BeOfType<BadRequestObjectResult>().Subject;
        bad.Value.Should().BeOfType<DefaultResponse<Payload>>().Which.Errors
            .Should().ContainSingle().Which.Message.Should().Be("bad");
    }

    [Fact]
    public void Result_WithoutDataOrErrors_AnswersNoContent()
    {
        new Probe().Plain(ApplicationResult<Payload>.Success()).Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public void Result_WithoutDataWhenEmptyMeansNotFound_AnswersNotFound()
    {
        var result = new Probe().WithFlag(ApplicationResult<Payload>.Success(), true);

        var notFound = result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFound.Value.Should().BeOfType<DefaultResponse<object>>();
    }

    [Fact]
    public void Result_WithDataWhenEmptyMeansNotFound_StillAnswersOk()
    {
        var result = new Probe().WithFlag(new Payload("x"), true);

        result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public void Result_WithNoResponse_AnswersInternalServerError()
    {
        var result = new Probe().WithFlag(null, false);

        var objectResult = result.Should().BeOfType<ObjectResult>().Subject;
        objectResult.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        objectResult.Value.Should().BeOfType<DefaultResponse<object>>();
    }

    [Fact]
    public void Result_UsesTheCurrentActivityTraceId_AndEmptyWithoutOne()
    {
        var withoutActivity = new Probe().WithFlag(null, false)
            .Should().BeOfType<ObjectResult>().Subject.Value.Should().BeOfType<DefaultResponse<object>>().Subject;
        withoutActivity.TraceId.Should().BeEmpty();

        using var activity = new Activity("test-request").Start();
        var traced = new Probe().WithFlag(new Payload("x"), false)
            .Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<DefaultResponse<Payload>>().Subject;

        traced.TraceId.Should().Be(activity.TraceId.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void IdIsNullOrEmpty_WithoutAnId_FailsValidation(string? id)
    {
        var result = Probe.Check(id is null ? null : Guid.Parse(id));

        result.IsFailure.Should().BeTrue();
        var error = result.Errors.Should().ContainSingle().Subject;
        error.Code.Value.Should().Be(10_003);
        error.InnerMessage.Should().Be("Id cannot be null");
    }

    [Fact]
    public void IdIsNullOrEmpty_WithAnId_Succeeds()
    {
        Probe.Check(Guid.NewGuid()).IsSuccess.Should().BeTrue();
    }
}
