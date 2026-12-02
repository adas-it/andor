using Moq;
using Andor.Foundation.ServerServices.Middlewares;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Andor.Foundation.Infrastructure.Tests;

public class GlobalExceptionHandlerMiddlewareTests
{
    [Fact]
    public async Task UnhandledException_ShouldBeLoggedWithThePathAndAnsweredWith500()
    {
        var logger = new Mock<ILogger<GlobalExceptionHandlerMiddleware>>();
        var context = new DefaultHttpContext();
        context.Request.Path = "/v1/account";
        context.Response.Body = new MemoryStream();
        var failure = new InvalidOperationException("boom");

        await new GlobalExceptionHandlerMiddleware(logger.Object).InvokeAsync(context, _ => throw failure);

        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        context.Response.ContentType.Should().Be("application/json");
        context.Response.Body.Length.Should().BePositive();
        logger.Verify(l => l.Log(
            LogLevel.Error,
            It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((state, _) => state.ToString() == "unexpected error | /v1/account"),
            failure,
            It.IsAny<Func<It.IsAnyType, Exception?, string>>()), Times.Once);
    }
}
