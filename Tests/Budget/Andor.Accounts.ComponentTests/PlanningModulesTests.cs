using Andor.Accounts.Application.Planning;
using Andor.Accounts.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.Configuration;

namespace Andor.Accounts.ComponentTests;

/// <summary>Where Accounts finds Tasks, Assets and Goals for Claude's connector.</summary>
public sealed class PlanningModulesTests
{
    [Theory]
    [InlineData("https://tasks.example.test", "https://gateway.example.test/accounts/mcp", "https://tasks.example.test/")]
    [InlineData(null, "https://gateway.example.test/accounts/mcp/", "https://gateway.example.test/tasks/")]
    [InlineData(null, "https://accounts.example.test/mcp", "https+http://tasks-service/")]
    [InlineData("", null, "https+http://tasks-service/")]
    public void TheAddress_IsTheOneSet_OrThroughTheGateway_OrTheNameInAspire(string? baseUrl, string? publicUrl, string expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Tasks:BaseUrl"] = baseUrl,
            ["Mcp:PublicUrl"] = publicUrl,
        }).Build();

        PlanningModules.BaseAddress(configuration, PlanningModule.Tasks).Should().Be(new Uri(expected));
    }
}
