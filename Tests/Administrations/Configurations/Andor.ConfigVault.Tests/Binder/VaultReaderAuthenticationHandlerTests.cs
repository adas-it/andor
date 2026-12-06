using System.Security.Claims;
using System.Text.Encodings.Web;
using Andor.ConfigVault.Application;
using Andor.ConfigVault.Binder;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.ConfigVault.Tests.Binder;

public class VaultReaderAuthenticationHandlerTests
{
    private const string FakeToken = "cv1.test-fake-token";

    private readonly Mock<IVaultBootstrapService> _vault = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(VaultReaderAuthenticationHandler Handler, DefaultHttpContext Context)> CreateAsync(bool https, string? authorization)
    {
        var options = new Mock<IOptionsMonitor<AuthenticationSchemeOptions>>();
        options.Setup(o => o.Get(It.IsAny<string>())).Returns(new AuthenticationSchemeOptions());
        var handler = new VaultReaderAuthenticationHandler(options.Object, NullLoggerFactory.Instance, UrlEncoder.Default, _vault.Object);
        var context = new DefaultHttpContext();
        context.Request.IsHttps = https;
        context.RequestAborted = Ct;
        if (authorization is not null)
            context.Request.Headers.Authorization = authorization;
        await handler.InitializeAsync(new AuthenticationScheme(VaultPermissions.ReaderScheme, null, typeof(VaultReaderAuthenticationHandler)), context);
        return (handler, context);
    }

    [Fact]
    public async Task Authenticate_OverPlainHttp_ShouldFailWithoutAskingTheVault()
    {
        var (handler, _) = await CreateAsync(https: false, "Bearer " + FakeToken);

        var result = await handler.AuthenticateAsync();

        result.Succeeded.Should().BeFalse();
        result.Failure!.Message.Should().Contain("HTTPS");
        _vault.Verify(v => v.AuthenticateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Bearer eyJ.test.jwt")]
    [InlineData("Basic dGVzdDp0ZXN0")]
    public async Task Authenticate_WithoutAReaderToken_ShouldProduceNoResult(string? authorization)
    {
        var (handler, _) = await CreateAsync(https: true, authorization);

        var result = await handler.AuthenticateAsync();

        result.None.Should().BeTrue();
        _vault.Verify(v => v.AuthenticateAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Authenticate_WithAnInactiveCredential_ShouldFail()
    {
        _vault.Setup(v => v.AuthenticateAsync(FakeToken, It.IsAny<CancellationToken>())).ReturnsAsync((VaultCredential?)null);
        var (handler, _) = await CreateAsync(https: true, "Bearer " + FakeToken);

        var result = await handler.AuthenticateAsync();

        result.Succeeded.Should().BeFalse();
        result.Failure!.Message.Should().Contain("Invalid or inactive");
        result.Failure.Message.Should().NotContain(FakeToken);
    }

    [Fact]
    public async Task Authenticate_WithAnActiveCredential_ShouldIdentifyTheServiceAndCredential()
    {
        var credential = VaultFixture.Credential("users");
        _vault.Setup(v => v.AuthenticateAsync(FakeToken, It.IsAny<CancellationToken>())).ReturnsAsync(credential);
        var (handler, _) = await CreateAsync(https: true, "Bearer " + FakeToken);

        var result = await handler.AuthenticateAsync();

        result.Succeeded.Should().BeTrue();
        var principal = result.Principal!;
        principal.FindFirstValue(ClaimTypes.NameIdentifier).Should().Be(credential.Id.Value.ToString());
        principal.FindFirstValue(ClaimTypes.Name).Should().Be("users");
        principal.Identity!.AuthenticationType.Should().Be(VaultPermissions.ReaderScheme);
        result.Ticket!.AuthenticationScheme.Should().Be(VaultPermissions.ReaderScheme);
    }

    [Fact]
    public async Task Challenge_ShouldAnswer401AskingForABearerToken()
    {
        var (handler, context) = await CreateAsync(https: true, null);

        await handler.ChallengeAsync(new AuthenticationProperties());

        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        context.Response.Headers.WWWAuthenticate.ToString().Should().Be("Bearer");
    }
}
