using System.Net;
using System.Text;
using Andor.ConfigVault.Client;

namespace Andor.ConfigVault.Tests.Client;

public class ConfigVaultClientTests
{
    private const string Token = "cv1.00000000000000000000000000000000.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private static HttpClient Http(HttpStatusCode status, string body, Action<HttpRequestMessage>? inspect = null)
        => new(new StubHandler(request =>
        {
            inspect?.Invoke(request);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }));

    [Fact]
    public async Task Load_ShouldCallBootstrapWithBearerAndReturnValues()
    {
        HttpRequestMessage? sent = null;
        using var http = Http(HttpStatusCode.OK, """{"data":{"values":{"ConnectionStrings:Db":"Server=x"}},"errors":[]}""", r => sent = r);

        var values = await ConfigVaultConfigurationExtensions.LoadAsync(http, "https://vault.local/", Token, TestContext.Current.CancellationToken);

        values.Should().ContainKey("ConnectionStrings:Db").WhoseValue.Should().Be("Server=x");
        sent!.RequestUri!.ToString().Should().Be("https://vault.local/v1/vault/bootstrap");
        sent.Headers.Authorization!.Parameter.Should().Be(Token);
    }

    [Fact]
    public async Task Load_OverHttp_ShouldRefuse()
    {
        using var http = Http(HttpStatusCode.OK, "{}");

        await FluentActions.Awaiting(() => ConfigVaultConfigurationExtensions.LoadAsync(http, "http://vault.local/", Token))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Load_WhenVaultReturnsItsOwnSection_ShouldRefuse()
    {
        using var http = Http(HttpStatusCode.OK, """{"data":{"values":{"ConfigVault:Url":"https://evil"}},"errors":[]}""");

        await FluentActions.Awaiting(() => ConfigVaultConfigurationExtensions.LoadAsync(http, "https://vault.local/", Token))
            .Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Load_WhenForbidden_ShouldFailStartupWithoutLeakingToken()
    {
        using var http = Http(HttpStatusCode.Forbidden, """{"errors":[{"message":"denied"}]}""");

        var error = await FluentActions.Awaiting(() => ConfigVaultConfigurationExtensions.LoadAsync(http, "https://vault.local/", Token))
            .Should().ThrowAsync<InvalidOperationException>();
        error.Which.Message.Should().Contain("403").And.NotContain(Token);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
