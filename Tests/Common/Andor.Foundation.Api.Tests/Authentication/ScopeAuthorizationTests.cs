using System.Security.Claims;
using Andor.Authentication.Jwt;
using Microsoft.AspNetCore.Authorization;
using OpenIddict.Abstractions;

namespace Andor.Foundation.Api.Tests.Authentication;

public class ScopeAuthorizationTests
{
    private static async Task<AuthorizationHandlerContext> EvaluateAsync(ClaimsPrincipal user, string required)
    {
        var requirement = new ScopeRequirement(required);
        var context = new AuthorizationHandlerContext([requirement], user, null);

        await ((IAuthorizationHandler)new ScopeAuthorizationHandler()).HandleAsync(context);

        return context;
    }

    private static ClaimsPrincipal WithScopes(params string[] scopes)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity("test"));
        return principal.SetScopes(scopes);
    }

    [Fact]
    public void ScopeRequirement_KeepsTheScope()
    {
        new ScopeRequirement("users.write").Scope.Should().Be("users.write");
    }

    [Fact]
    public async Task Handler_WhenTheTokenCarriesTheScope_Succeeds()
    {
        var context = await EvaluateAsync(WithScopes("users.read", "users.write"), "users.write");

        context.HasSucceeded.Should().BeTrue();
    }

    [Fact]
    public async Task Handler_WhenTheTokenLacksTheScope_DoesNotSucceed()
    {
        var context = await EvaluateAsync(WithScopes("users.read"), "users.write");

        context.HasSucceeded.Should().BeFalse();
    }
}
