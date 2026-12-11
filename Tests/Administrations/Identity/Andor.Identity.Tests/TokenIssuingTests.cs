using Moq;
using Andor.Identity.Application;
using Andor.Identity.RestApi.Controllers;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;
using MvcSignInResult = Microsoft.AspNetCore.Mvc.SignInResult;

namespace Andor.Identity.Tests;

public sealed class TokenIssuingTests
{
    [Fact]
    public async Task PasswordGrantIssuesTheSubjectAndTheUserName()
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var user = await AccountFixture.CreateAsync(accounts, "ana");
        var controller = new TokenController(accounts, AccountFixture.Groups(db, clock), Mock.Of<IOpenIddictApplicationManager>());
        ControllerContextFixture.Attach(controller, new OpenIddictRequest
        {
            GrantType = GrantTypes.Password,
            Username = "ana",
            Password = AccountFixture.StrongPassword,
        });

        var result = await controller.Exchange();

        var principal = result.Should().BeOfType<MvcSignInResult>().Subject.Principal;
        principal.GetClaim(Claims.Subject).Should().Be(user.Id.ToString());
        principal.GetClaim(Claims.Name).Should().Be("ana");
    }

    [Fact]
    public async Task RefreshTokenGrantKeepsTheSubjectOfAnActiveAccount()
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var user = await AccountFixture.CreateAsync(accounts, "ana");
        var controller = new TokenController(accounts, AccountFixture.Groups(db, clock), Mock.Of<IOpenIddictApplicationManager>());
        var authentication = ControllerContextFixture.Attach(
            controller, new OpenIddictRequest { GrantType = GrantTypes.RefreshToken });
        ControllerContextFixture.SessionIs(authentication, AccountAuthentication.CreateSessionPrincipal(user, false));

        var result = await controller.Exchange();

        result.Should().BeOfType<MvcSignInResult>()
            .Which.Principal.GetClaim(Claims.Subject).Should().Be(user.Id.ToString());
    }

    [Theory]
    [InlineData("offline_access", true)]
    [InlineData(null, false)]
    public async Task PasswordGrantGivesARefreshTokenOnlyWhenAsked(string? scope, bool expected)
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var user = await AccountFixture.CreateAsync(accounts, "ana");
        var controller = new TokenController(accounts, AccountFixture.Groups(db, clock), Mock.Of<IOpenIddictApplicationManager>());
        ControllerContextFixture.Attach(controller, new OpenIddictRequest
        {
            GrantType = GrantTypes.Password,
            Username = "ana",
            Password = AccountFixture.StrongPassword,
            Scope = scope,
        });

        var result = await controller.Exchange();

        var principal = result.Should().BeOfType<MvcSignInResult>().Subject.Principal;
        principal.HasScope(Scopes.OfflineAccess).Should().Be(expected);
        var stamp = principal.FindFirst(AccountAuthentication.SecurityStampClaim);
        stamp!.Value.Should().Be(user.SecurityStamp);
        stamp.GetDestinations().Should().BeEmpty("it never goes into the access token");
    }

    [Fact]
    public async Task RefreshTokenGrantIsRefusedAfterTheSecurityStampChanges()
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var user = await AccountFixture.CreateAsync(accounts, "ana");
        var session = AccountAuthentication.CreateSessionPrincipal(user, false);
        user.SecurityStamp = "changed-since";
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var controller = new TokenController(accounts, AccountFixture.Groups(db, clock), Mock.Of<IOpenIddictApplicationManager>());
        var authentication = ControllerContextFixture.Attach(
            controller, new OpenIddictRequest { GrantType = GrantTypes.RefreshToken });
        ControllerContextFixture.SessionIs(authentication, session);

        var result = await controller.Exchange();

        result.Should().NotBeOfType<MvcSignInResult>();
    }

    [Fact]
    public async Task AuthorizeWithASessionRebuildsTheIdentityWithTheTenant()
    {
        var clock = AccountFixture.Clock();
        using var db = await AccountFixture.SeededDatabaseAsync(clock);
        var accounts = AccountFixture.Service(db, clock);
        var user = await AccountFixture.CreateAsync(accounts, "ana");
        var controller = new ConnectController(AccountFixture.Groups(db, clock), Mock.Of<IOpenIddictApplicationManager>(),
            Mock.Of<IOpenIddictAuthorizationManager>());
        var authentication = ControllerContextFixture.Attach(controller, new OpenIddictRequest { Scope = Scopes.OpenId });
        ControllerContextFixture.SessionIs(authentication, AccountAuthentication.CreateSessionPrincipal(user, false));

        var result = await controller.Authorize();

        var principal = result.Should().BeOfType<MvcSignInResult>().Subject.Principal;
        principal.GetClaim(Claims.Subject).Should().Be(user.Id.ToString());
        principal.GetClaim("tenant_id").Should().Be("TenantA");
        principal.HasClaim(claim => claim.Type == AccountAuthentication.SecurityStampClaim).Should().BeFalse();
    }
}
