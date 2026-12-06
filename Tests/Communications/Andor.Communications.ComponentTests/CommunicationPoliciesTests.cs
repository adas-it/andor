using System.Security.Claims;
using Andor.Communications.RestApi;
using Andor.Communications.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;

namespace Andor.Communications.ComponentTests;

/// <summary>Who may send notifications and who may administer them, as decided by the real authorization policies.</summary>
public class CommunicationPoliciesTests
{
    private static ServiceProvider Build(Dictionary<string, string?>? settings = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings ?? []).Build();
        return new ServiceCollection()
            .AddLogging()
            .AddCommunicationPolicies(configuration)
            .BuildServiceProvider();
    }

    private static ClaimsPrincipal User(bool authenticated, string[] scopes, params string[] roles)
    {
        var claims = new List<Claim>();
        claims.AddRange(scopes.Select(s => new Claim(OpenIddictConstants.Claims.Private.Scope, s)));
        claims.AddRange(roles.Select(r => new Claim(OpenIddictConstants.Claims.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticated ? "test" : null));
    }

    private static async Task<bool> AllowedAsync(ServiceProvider provider, ClaimsPrincipal user, string policy)
        => (await provider.GetRequiredService<IAuthorizationService>().AuthorizeAsync(user, null, policy)).Succeeded;

    [Theory]
    [InlineData(CommunicationPolicies.WriteScope, true)]
    [InlineData(CommunicationPolicies.AdminScope, true)]
    [InlineData("other.scope", false)]
    public async Task Send_RequiresTheWriteOrAdminScope(string scope, bool expected)
    {
        using var provider = Build();

        (await AllowedAsync(provider, User(true, [scope]), CommunicationPolicies.Send)).Should().Be(expected);
    }

    [Fact]
    public async Task Send_RefusesAnAnonymousCaller_EvenWithTheScope()
    {
        using var provider = Build();

        (await AllowedAsync(provider, User(false, [CommunicationPolicies.WriteScope]), CommunicationPolicies.Send)).Should().BeFalse();
    }

    [Fact]
    public async Task Admin_NeedsTheAdminScopeAndAnAdministratorGroup_ByDefaultAdmin()
    {
        using var provider = Build();

        (await AllowedAsync(provider, User(true, [CommunicationPolicies.AdminScope], "Admin"), CommunicationPolicies.Admin)).Should().BeTrue();
        (await AllowedAsync(provider, User(true, [CommunicationPolicies.AdminScope], "admin"), CommunicationPolicies.Admin)).Should().BeTrue();
        (await AllowedAsync(provider, User(true, [CommunicationPolicies.AdminScope], "Support"), CommunicationPolicies.Admin)).Should().BeFalse();
        (await AllowedAsync(provider, User(true, [CommunicationPolicies.WriteScope], "Admin"), CommunicationPolicies.Admin)).Should().BeFalse();
    }

    [Fact]
    public async Task Admin_UsesTheConfiguredAdministratorGroups()
    {
        using var provider = Build(new() { ["Authorization:AdministratorGroups:0"] = "Support" });

        (await AllowedAsync(provider, User(true, [CommunicationPolicies.AdminScope], "Support"), CommunicationPolicies.Admin)).Should().BeTrue();
        (await AllowedAsync(provider, User(true, [CommunicationPolicies.AdminScope], "Admin"), CommunicationPolicies.Admin)).Should().BeFalse();
    }

    [Fact]
    public void IsInAnyGroup_ReadsBothTheOpenIddictAndTheClaimTypesRole()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "Ops")], "test"));

        CommunicationPoliciesExtensions.IsInAnyGroup(principal, ["ops"]).Should().BeTrue();
        CommunicationPoliciesExtensions.IsInAnyGroup(principal, ["Admin"]).Should().BeFalse();
    }
}
