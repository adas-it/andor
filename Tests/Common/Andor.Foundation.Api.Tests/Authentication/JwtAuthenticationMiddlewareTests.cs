using Andor.Authentication.Jwt;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Andor.Foundation.Api.Tests.Authentication;

public class JwtAuthenticationMiddlewareTests
{
    private static IConfiguration Configuration(string? authority)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IdentityProvider:Authority"] = authority })
            .Build();

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void ConfigureJwt_WithoutAnAuthority_RegistersNothing(string? authority)
    {
        var services = new ServiceCollection();

        var returned = services.ConfigureJwt(Configuration(authority));

        returned.Should().BeSameAs(services);
        services.Should().BeEmpty();
    }

    [Fact]
    public void ConfigureJwt_WithAnAuthority_WiresClaimsTransformationScopeHandlerAndPolicies()
    {
        var services = new ServiceCollection().AddLogging();

        services.ConfigureJwt(Configuration("https://identity.example.test"));

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IClaimsTransformation>().Should().BeOfType<ClaimsTransformer>();
        provider.GetServices<IAuthorizationHandler>().Should().ContainSingle(h => h is ScopeAuthorizationHandler);
        var authorization = provider.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
        authorization.FallbackPolicy.Should().NotBeNull();
        authorization.FallbackPolicy.Requirements.Should().ContainSingle(r => r is Microsoft.AspNetCore.Authorization.Infrastructure.DenyAnonymousAuthorizationRequirement);
        authorization.DefaultPolicy.AuthenticationSchemes.Should().ContainSingle();
        var authentication = provider.GetRequiredService<IOptions<AuthenticationOptions>>().Value;
        authentication.DefaultScheme.Should().Be(authorization.DefaultPolicy.AuthenticationSchemes[0]);
        authentication.DefaultChallengeScheme.Should().Be(authentication.DefaultScheme);
    }
}
