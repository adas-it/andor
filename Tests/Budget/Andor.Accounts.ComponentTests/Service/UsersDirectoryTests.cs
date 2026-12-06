using System.Net;
using System.Net.Http.Headers;
using Andor.Accounts.Service;
using Microsoft.Extensions.Logging.Abstractions;

namespace Andor.Accounts.ComponentTests.Service;

public class UsersDirectoryTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(respond(request));
        }
    }

    private static UsersDirectory Directory(StubHandler handler)
        => new(new HttpClient(handler) { BaseAddress = new Uri("http://users.test/") }, NullLogger<UsersDirectory>.Instance);

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, new MediaTypeHeaderValue("application/json")) };

    [Fact]
    public async Task OwnName_ReadsTheNameFromTheUsersEnvelope_WithTheCallersToken()
    {
        var userId = Guid.NewGuid();
        var handler = new StubHandler(_ => Json("""{"data":{"firstName":"Ana","lastName":"Silva"}}"""));

        var name = await Directory(handler).OwnNameAsync(userId, "the-token", TestContext.Current.CancellationToken);

        Assert.Equal(("Ana", "Silva"), name);
        Assert.Equal($"/v1/users/{userId:D}", handler.Request?.RequestUri?.AbsolutePath);
        Assert.Equal("Bearer", handler.Request?.Headers.Authorization?.Scheme);
        Assert.Equal("the-token", handler.Request?.Headers.Authorization?.Parameter);
    }

    [Fact]
    public async Task OwnName_WhenUsersAnswersWithAnError_IsNull()
    {
        var handler = new StubHandler(_ => Json("{}", HttpStatusCode.NotFound));

        var name = await Directory(handler).OwnNameAsync(Guid.NewGuid(), "t", TestContext.Current.CancellationToken);

        Assert.Null(name);
    }

    [Fact]
    public async Task OwnName_WhenTheEnvelopeHasNoUser_IsNull()
    {
        var handler = new StubHandler(_ => Json("""{"data":null}"""));

        var name = await Directory(handler).OwnNameAsync(Guid.NewGuid(), "t", TestContext.Current.CancellationToken);

        Assert.Null(name);
    }

    [Fact]
    public async Task OwnName_WhenUsersCannotBeReached_IsNullInsteadOfFailing()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection refused"));

        var name = await Directory(handler).OwnNameAsync(Guid.NewGuid(), "t", TestContext.Current.CancellationToken);

        Assert.Null(name);
    }

    [Fact]
    public async Task OwnName_WhenCancelled_StillPropagatesTheCancellation()
    {
        var handler = new StubHandler(_ => throw new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await Directory(handler).OwnNameAsync(Guid.NewGuid(), "t", TestContext.Current.CancellationToken));
    }
}
