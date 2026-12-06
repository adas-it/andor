using System.Reflection;
using Andor.Documentation.Swagger.OperationFilter;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Moq;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Andor.Foundation.Api.Tests;

public class AuthorizeCheckOperationFilterTests
{
    private sealed class ProtectedController
    {
        public static void Secured() { }

        [AllowAnonymous]
        public static void OpenMethod() { }
    }

    [AllowAnonymous]
    private sealed class OpenController
    {
        public static void Anything() { }
    }

    private static OperationFilterContext ContextFor(Type controller, string method)
        => new(
            new Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription(),
            Mock.Of<ISchemaGenerator>(),
            new SchemaRepository(),
            null,
            controller.GetMethod(method) ?? throw new InvalidOperationException(method));

    private static OpenApiOperation Apply(Type controller, string method, OpenApiOperation operation)
    {
        new AuthorizeCheckOperationFilter().Apply(operation, ContextFor(controller, method));
        return operation;
    }

    [Fact]
    public void Apply_ProtectedOperationWithoutResponses_ShouldCreateResponsesWith401And403()
    {
        var operation = Apply(typeof(ProtectedController), nameof(ProtectedController.Secured), new OpenApiOperation { Responses = null });

        Assert.NotNull(operation.Responses);
        operation.Responses.Keys.Should().BeEquivalentTo("401", "403");
    }

    [Fact]
    public void Apply_ProtectedOperationWithExistingResponses_ShouldKeepThemAndAddMissingOnes()
    {
        var existing = new OpenApiResponse { Description = "Custom unauthorized" };
        var operation = new OpenApiOperation { Responses = new OpenApiResponses { ["200"] = new OpenApiResponse(), ["401"] = existing } };

        Apply(typeof(ProtectedController), nameof(ProtectedController.Secured), operation);

        operation.Responses.Keys.Should().BeEquivalentTo("200", "401", "403");
        operation.Responses["401"].Should().BeSameAs(existing);
    }

    [Fact]
    public void Apply_AllowAnonymousOnMethod_ShouldNotAddResponses()
    {
        var operation = Apply(typeof(ProtectedController), nameof(ProtectedController.OpenMethod), new OpenApiOperation { Responses = null });

        operation.Responses.Should().BeNull();
    }

    [Fact]
    public void Apply_AllowAnonymousOnClass_ShouldNotAddResponses()
    {
        var operation = Apply(typeof(OpenController), nameof(OpenController.Anything), new OpenApiOperation { Responses = null });

        operation.Responses.Should().BeNull();
    }
}
