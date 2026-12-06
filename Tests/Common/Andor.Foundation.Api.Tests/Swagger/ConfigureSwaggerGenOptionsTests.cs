using Andor.Documentation.Swagger;
using Asp.Versioning;
using Asp.Versioning.ApiExplorer;
using Moq;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Andor.Foundation.Api.Tests.Swagger;

public class ConfigureSwaggerGenOptionsTests
{
    private static ConfigureSwaggerGenOptions For(params ApiVersionDescription[] descriptions)
    {
        var provider = new Mock<IApiVersionDescriptionProvider>();
        provider.SetupGet(p => p.ApiVersionDescriptions).Returns(descriptions);
        return new ConfigureSwaggerGenOptions(provider.Object);
    }

    [Fact]
    public void Configure_AddsOneDocumentPerApiVersion()
    {
        var options = new SwaggerGenOptions();

        For(new ApiVersionDescription(new ApiVersion(1, 0), "v1", false),
                new ApiVersionDescription(new ApiVersion(2, 0), "v2", false))
            .Configure(options);

        var docs = options.SwaggerGeneratorOptions.SwaggerDocs;
        docs.Keys.Should().BeEquivalentTo("v1", "v2");
        docs["v1"].Title.Should().Be("Andor.Api");
        docs["v2"].Version.Should().Be("2.0");
        docs["v1"].Description.Should().BeNull();
    }

    [Fact]
    public void Configure_MarksDeprecatedVersionsInTheDescription()
    {
        var options = new SwaggerGenOptions();

        For(new ApiVersionDescription(new ApiVersion(1, 0), "v1", true)).Configure(options);

        options.SwaggerGeneratorOptions.SwaggerDocs["v1"].Description.Should().Be(" (deprecated)");
    }

    [Fact]
    public void Configure_WithoutVersions_AddsNoDocuments()
    {
        var options = new SwaggerGenOptions();

        For().Configure(options);

        options.SwaggerGeneratorOptions.SwaggerDocs.Should().BeEmpty();
    }
}
