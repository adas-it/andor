using System.Security.Claims;
using Andor.Authentication.Jwt;

namespace Andor.Foundation.Api.Tests;

public class ClaimsTransformerTests
{
    private readonly ClaimsTransformer _transformer = new();

    private static ClaimsPrincipal Principal(string? authenticationType, params Claim[] claims)
        => new(new ClaimsIdentity(claims, authenticationType));

    [Fact]
    public async Task TransformAsync_AuthenticatedWithRealmRoles_ShouldAddRoleClaims()
    {
        var principal = Principal("Bearer", new Claim("realm_access", """{"roles":["Admin","Editor"]}"""));

        var result = await _transformer.TransformAsync(principal);

        result.Should().BeSameAs(principal);
        result.FindAll(ClaimTypes.Role).Select(c => c.Value).Should().BeEquivalentTo("Admin", "Editor");
        result.IsInRole("Admin").Should().BeTrue();
    }

    [Fact]
    public async Task TransformAsync_AuthenticatedWithEmptyRoles_ShouldNotAddRoleClaims()
    {
        var principal = Principal("Bearer", new Claim("realm_access", """{"roles":[]}"""));

        var result = await _transformer.TransformAsync(principal);

        result.FindAll(ClaimTypes.Role).Should().BeEmpty();
    }

    [Fact]
    public async Task TransformAsync_RealmAccessWithoutRoles_ShouldThrow()
    {
        var principal = Principal("Bearer", new Claim("realm_access", """{"other":[]}"""));

        var act = () => _transformer.TransformAsync(principal);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*no roles*");
    }

    [Fact]
    public async Task TransformAsync_NotAuthenticated_ShouldLeavePrincipalUnchanged()
    {
        var principal = Principal(null, new Claim("realm_access", """{"roles":["Admin"]}"""));

        var result = await _transformer.TransformAsync(principal);

        result.FindAll(ClaimTypes.Role).Should().BeEmpty();
        result.Claims.Should().ContainSingle();
    }

    [Fact]
    public async Task TransformAsync_AuthenticatedWithoutRealmAccess_ShouldLeavePrincipalUnchanged()
    {
        var principal = Principal("Bearer", new Claim("sub", "user-1"));

        var result = await _transformer.TransformAsync(principal);

        result.Claims.Should().ContainSingle(c => c.Type == "sub");
    }

    [Fact]
    public async Task TransformAsync_PrincipalWithoutClaimsIdentity_ShouldThrow()
    {
        var act = () => _transformer.TransformAsync(new ClaimsPrincipal());

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*no claims identity*");
    }
}
