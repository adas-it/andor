using Andor.Documentation.Swagger.OperationFilter;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.OpenApi;
using Moq;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Andor.Foundation.Api.Tests.Swagger;

public class SwaggerDefaultValuesFilterTests
{
    private static ModelMetadata Described(string? text)
    {
        var metadata = new Mock<ModelMetadata>(ModelMetadataIdentity.ForType(typeof(string)));
        metadata.SetupGet(m => m.Description).Returns(text);
        return metadata.Object;
    }

    private static OperationFilterContext Context(params (string Name, string? Description)[] parameters)
    {
        var description = new ApiDescription { ActionDescriptor = new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor() };

        foreach (var (name, text) in parameters)
        {
            description.ParameterDescriptions.Add(new ApiParameterDescription
            {
                Name = name,
                ModelMetadata = Described(text),
            });
        }

        return new OperationFilterContext(description, Mock.Of<ISchemaGenerator>(), new SchemaRepository(), null,
            typeof(SwaggerDefaultValuesFilterTests).GetMethod(nameof(Context), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            ?? throw new InvalidOperationException());
    }

    [Fact]
    public void Apply_WithoutParameters_KeepsTheDeprecatedFlagAndLeavesParametersNull()
    {
        var operation = new OpenApiOperation { Deprecated = true, Parameters = null };

        new SwaggerDefaultValuesFilter().Apply(operation, Context());

        operation.Deprecated.Should().BeTrue();
        operation.Parameters.Should().BeNull();
    }

    [Fact]
    public void Apply_FillsMissingParameterDescriptionsFromTheModelMetadata_AndKeepsExistingOnes()
    {
        var operation = new OpenApiOperation
        {
            Parameters =
            [
                new OpenApiParameter { Name = "page" },
                new OpenApiParameter { Name = "size", Description = "kept" },
            ],
        };

        new SwaggerDefaultValuesFilter().Apply(operation, Context(("page", "Page number"), ("size", "ignored")));

        operation.Parameters.Select(p => p.Description).Should().Equal("Page number", "kept");
    }
}
