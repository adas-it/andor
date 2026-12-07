using Moq;
using System.Security.Claims;
using Andor.Identity.Application;
using Andor.Identity.Infrastructure;
using Andor.Identity.Service.Controllers;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;

namespace Andor.Identity.Tests;

public sealed class AccountControllerLoginTests
{
    private static AccountController Controller(AppDbContext db, AccountService accounts, TimeProvider clock)
    {
        var antiforgery = new Mock<IAntiforgery>();
        antiforgery.Setup(a => a.GetAndStoreTokens(It.IsAny<HttpContext>()))
            .Returns(new AntiforgeryTokenSet("request", "cookie", "field", "header"));
        var registry = new ExternalProviderRegistry(
            new EphemeralDataProtectionProvider(),
            Mock.Of<IAuthenticationSchemeProvider>(),
            Mock.Of<IOptionsMonitorCache<OpenIdConnectOptions>>(),
            Mock.Of<IServiceScopeFactory>(),
            Mock.Of<ILogger<ExternalProviderRegistry>>());

        return new AccountController(
            accounts, AccountFixture.Totp(clock), antiforgery.Object, Mock.Of<IOpenIddictApplicationManager>(),
            new ExternalSignInService(db, clock), registry, new ConfigurationBuilder().Build(), Mock.Of<IPasswordResetSender>());
    }

    [Fact]
    public async Task OpeningTheLoginSignedInRedirectsToTheLocalReturnUrl()
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var controller = Controller(db, AccountFixture.Service(db, clock), clock);
        ControllerContextFixture.Attach(controller);
        controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity([], "session"));

        var result = await controller.Login("/home", false, TestContext.Current.CancellationToken);

        result.Should().BeOfType<LocalRedirectResult>().Which.Url.Should().Be("/home");
    }

    [Fact]
    public async Task WrongPasswordShowsTheLoginAgainKeepingTheReturnUrl()
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        await AccountFixture.CreateAsync(accounts, "ana");
        var controller = Controller(db, accounts, clock);
        ControllerContextFixture.Attach(controller);

        var result = await controller.Login("ana", "wrong-password", "/home", TestContext.Current.CancellationToken);

        controller.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        var view = result.Should().BeOfType<ViewResult>().Subject;
        view.Model.Should().BeOfType<ProviderLoginViewModel>().Which.ReturnUrl.Should().Be("/home");
    }

    [Fact]
    public async Task RightPasswordSignsInAndRedirects()
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        await AccountFixture.CreateAsync(accounts, "ana");
        var controller = Controller(db, accounts, clock);
        var authentication = ControllerContextFixture.Attach(controller);

        var result = await controller.Login("ana", AccountFixture.StrongPassword, "/home", TestContext.Current.CancellationToken);

        result.Should().BeOfType<LocalRedirectResult>().Which.Url.Should().Be("/home");
        authentication.Verify(a => a.SignInAsync(
            It.IsAny<HttpContext>(), AccountAuthentication.SessionScheme, It.IsAny<ClaimsPrincipal>(),
            It.IsAny<AuthenticationProperties>()), Times.Once);
    }
}
