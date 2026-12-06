using Andor.Documentation.Swagger;
using Asp.Versioning.ApiExplorer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Andor.Foundation.Api.Tests.Swagger;

public class SwaggerExtensionTests
{
    private static WebApplicationBuilder BuilderWith(Dictionary<string, string?> settings)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);
        return builder;
    }

    [Fact]
    public void AddSwagger_DefinesTheOAuth2SchemeFromTheIdentityProviderSettings_AndTheV1Document()
    {
        var builder = BuilderWith(new()
        {
            ["IdentityProvider:Authority"] = "https://identity.example.test",
            ["IdentityProvider:Scopes:0"] = "accounts.read",
        });

        var returned = builder.AddSwagger();
        builder.Services.AddControllers();
        using var provider = builder.Services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<SwaggerGenOptions>>().Value;

        returned.Should().BeSameAs(builder);
        var scheme = options.SwaggerGeneratorOptions.SecuritySchemes["oauth2"];
        scheme.Type.Should().Be(SecuritySchemeType.OAuth2);
        var flow = scheme.Flows?.AuthorizationCode;
        Assert.NotNull(flow);
        flow.AuthorizationUrl.Should().Be(new Uri("https://identity.example.test/connect/authorize"));
        flow.TokenUrl.Should().Be(new Uri("https://identity.example.test/connect/token"));
        flow.Scopes.Should().ContainKey("accounts.read");
        provider.GetRequiredService<IApiVersionDescriptionProvider>().Should().NotBeNull();
    }
}
