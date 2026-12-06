using Andor.Documentation.Swagger;
using Microsoft.Extensions.Configuration;

namespace Andor.Foundation.Api.Tests;

public class IdentityProviderBindingTests
{
    [Fact]
    public void Get_FromIdentityProviderSection_ShouldBindAllOptions()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["IdentityProvider:Authority"] = "https://idp.example.test/realm",
                ["IdentityProvider:Scopes:0"] = "openid",
                ["IdentityProvider:Scopes:1"] = "profile",
                ["IdentityProvider:SwaggerClientId"] = "swagger-ui",
                ["IdentityProvider:SecretKey"] = "placeholder-value",
            })
            .Build();

        var options = configuration.GetSection("IdentityProvider").Get<IdentityProvider>();

        Assert.NotNull(options);
        options.Authority.Should().Be("https://idp.example.test/realm");
        options.Scopes.Should().Equal("openid", "profile");
        options.SwaggerClientId.Should().Be("swagger-ui");
        options.SecretKey.Should().Be("placeholder-value");
    }

    [Fact]
    public void Defaults_ShouldBeEmpty()
    {
        var options = new IdentityProvider();

        options.Authority.Should().BeEmpty();
        options.Scopes.Should().BeEmpty();
        options.SwaggerClientId.Should().BeEmpty();
        options.SecretKey.Should().BeEmpty();
    }
}
