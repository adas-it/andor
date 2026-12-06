using Andor.Goals.Binder;
using Andor.Goals.RestApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Goals.Domain.Tests;

public class GoalsRegistrationTests
{
    private static readonly System.Reflection.Assembly RestApiAssembly = typeof(ApiExtensions).Assembly;

    [Fact]
    public void UseApi_ReturnsTheSameServiceCollection()
    {
        var services = new ServiceCollection();

        var result = services.UseApi();

        result.Should().BeSameAs(services);
    }

    [Fact]
    public void UseApi_AddsTheRestApiAssemblyAsAnApplicationPart()
    {
        var services = new ServiceCollection();

        _ = services.UseApi();

        using var provider = services.BuildServiceProvider();
        var manager = provider.GetRequiredService<ApplicationPartManager>();
        manager.ApplicationParts.OfType<AssemblyPart>()
            .Should().Contain(part => part.Assembly == RestApiAssembly);
    }

    [Fact]
    public void UseGoals_ReturnsTheSameBuilderAndRegistersTheRestApiPart()
    {
        var builder = WebApplication.CreateBuilder();

        var result = builder.UseGoals();

        result.Should().BeSameAs(builder);
        using var provider = builder.Services.BuildServiceProvider();
        var manager = provider.GetRequiredService<ApplicationPartManager>();
        manager.ApplicationParts.OfType<AssemblyPart>()
            .Should().Contain(part => part.Assembly == RestApiAssembly);
    }
}
