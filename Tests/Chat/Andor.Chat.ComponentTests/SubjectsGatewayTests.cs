using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Andor.Chat.Application;
using Andor.Chat.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Andor.Chat.ComponentTests;

public sealed class SubjectsGatewayTests
{
    [Fact]
    public async Task AssetsAsync_EmptyIds_ReturnsEmptyWithoutCallingHttp()
    {
        var calls = 0;
        var gateway = CreateGateway(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var result = await gateway.AssetsAsync(Guid.NewGuid(), [], CancellationToken.None);

        result.Should().BeEmpty();
        calls.Should().Be(0);
    }

    [Fact]
    public async Task ProjectsAsync_EmptyIds_ReturnsEmptyWithoutCallingHttp()
    {
        var calls = 0;
        var gateway = CreateGateway(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var result = await gateway.ProjectsAsync(Guid.NewGuid(), [], CancellationToken.None);

        result.Should().BeEmpty();
        calls.Should().Be(0);
    }

    [Fact]
    public async Task AssetsAsync_FiltersRequestedIds_AndForwardsCallerBearerToken()
    {
        var wantedId = Guid.NewGuid();
        var otherId = Guid.NewGuid();
        AuthenticationHeaderValue? capturedAuth = null;

        var gateway = CreateGateway(req =>
        {
            capturedAuth = req.Headers.Authorization;
            var payload = JsonSerializer.Serialize(new
            {
                data = new object[]
                {
                    new { id = wantedId, name = "House", color = "#123456", coverScene = 2, templateKey = "home" },
                    new { id = otherId, name = "Other", color = (string?)null, coverScene = (int?)null, templateKey = (string?)null }
                }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        }, bearerToken: "caller-token");

        var result = await gateway.AssetsAsync(Guid.NewGuid(), [wantedId], CancellationToken.None);

        capturedAuth.Should().NotBeNull();
        capturedAuth!.Scheme.Should().Be("Bearer");
        capturedAuth.Parameter.Should().Be("caller-token");
        result.Should().ContainKey(wantedId);
        result.Should().NotContainKey(otherId);
        result[wantedId].Type.Should().Be("asset");
        result[wantedId].Name.Should().Be("House");
        result[wantedId].Color.Should().Be("#123456");
    }

    [Fact]
    public async Task ProjectsAsync_FiltersRequestedIds_AndForwardsHttpContextHeader()
    {
        var wantedId = Guid.NewGuid();
        AuthenticationHeaderValue? capturedAuth = null;

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Headers.Authorization = "Bearer ctx-token";

        var gateway = CreateGateway(req =>
        {
            capturedAuth = req.Headers.Authorization;
            var payload = JsonSerializer.Serialize(new
            {
                data = new[]
                {
                    new { id = wantedId, name = "Trip", color = "#abcdef", coverScene = 1, templateKey = "travel" }
                }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        }, httpContext: httpContext);

        var result = await gateway.ProjectsAsync(Guid.NewGuid(), [wantedId], CancellationToken.None);

        capturedAuth!.Parameter.Should().Be("ctx-token");
        result.Should().ContainKey(wantedId);
        result[wantedId].Type.Should().Be("project");
        result[wantedId].Name.Should().Be("Trip");
    }

    [Fact]
    public async Task AssetsAsync_ForwardsAccessTokenQueryParam_WhenHeaderMissing()
    {
        var wantedId = Guid.NewGuid();
        AuthenticationHeaderValue? capturedAuth = null;

        var httpContext = new DefaultHttpContext();
        httpContext.Request.QueryString = new QueryString("?access_token=query-token");

        var gateway = CreateGateway(req =>
        {
            capturedAuth = req.Headers.Authorization;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"data\":[]}", Encoding.UTF8, "application/json")
            };
        }, httpContext: httpContext);

        var result = await gateway.AssetsAsync(Guid.NewGuid(), [wantedId], CancellationToken.None);

        capturedAuth!.Parameter.Should().Be("query-token");
        result.Should().BeEmpty();
    }

    [Fact]
    public async Task AssetsAsync_NonSuccessStatus_ReturnsEmpty()
    {
        var gateway = CreateGateway(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var result = await gateway.AssetsAsync(Guid.NewGuid(), [Guid.NewGuid()], CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task ProjectsAsync_HttpRequestException_ReturnsEmpty()
    {
        var gateway = CreateGateway(_ => throw new HttpRequestException("unreachable"));

        var result = await gateway.ProjectsAsync(Guid.NewGuid(), [Guid.NewGuid()], CancellationToken.None);

        result.Should().BeEmpty();
    }

    private static SubjectsGateway CreateGateway(
        Func<HttpRequestMessage, HttpResponseMessage> handler,
        string? bearerToken = null,
        HttpContext? httpContext = null)
    {
        var client = new HttpClient(new StubHandler(handler)) { BaseAddress = new Uri("http://localhost/") };
        var factory = new StubHttpClientFactory(client);
        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        var caller = new ChatCallerContext { BearerToken = bearerToken };
        return new SubjectsGateway(factory, accessor, caller, NullLogger<SubjectsGateway>.Instance);
    }

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}
