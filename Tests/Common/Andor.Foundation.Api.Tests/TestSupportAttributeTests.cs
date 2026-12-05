using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;

namespace Andor.Foundation.Api.Tests;

/// <summary>The gate of the e2e test-support endpoints (work item #105).</summary>
public class TestSupportAttributeTests
{
    private static IConfiguration Settings(string? enabled)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [TestSupportAttribute.SettingKey] = enabled })
            .Build();

    private static IHostEnvironment Environment(string name)
        => Mock.Of<IHostEnvironment>(e => e.EnvironmentName == name);

    private static ResourceExecutingContext Request(string? enabled, string environment)
    {
        var services = new ServiceCollection()
            .AddSingleton(Settings(enabled))
            .AddSingleton(Environment(environment))
            .BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor());
        return new ResourceExecutingContext(action, [], []);
    }

    [Theory]
    [InlineData("true", "Development", true)]
    [InlineData("true", "Staging", true)]
    [InlineData("true", "Production", false)]
    [InlineData("false", "Development", false)]
    [InlineData(null, "Development", false)]
    public void IsEnabled_OnlyWhenTheSettingIsOn_AndNotInProduction(string? enabled, string environment, bool expected)
        => TestSupportAttribute.IsEnabled(Settings(enabled), Environment(environment)).Should().Be(expected);

    [Theory]
    [InlineData("e2e+run1-1@familybudget.test", true)]
    [InlineData("  E2E@FamilyBudget.TEST ", true)]
    [InlineData("ada@example.com", false)]
    [InlineData("@familybudget.test", false)]
    [InlineData("e2e@familybudget.test.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsTestEmail_OnlyAcceptsTheReservedTestDomain(string? email, bool expected)
        => TestSupportAttribute.IsTestEmail(email).Should().Be(expected);

    [Fact]
    public void Filter_AnswersNotFound_WhenDisabled()
    {
        var context = Request("false", "Development");
        var filter = new TestSupportAttribute();

        filter.OnResourceExecuting(context);
        filter.OnResourceExecuted(new ResourceExecutedContext(context, []));

        context.Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public void Filter_LetsTheRequestThrough_WhenEnabled()
    {
        var context = Request("true", "Development");

        new TestSupportAttribute().OnResourceExecuting(context);

        context.Result.Should().BeNull();
    }
}
