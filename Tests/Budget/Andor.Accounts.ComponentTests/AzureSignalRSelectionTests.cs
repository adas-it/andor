using Andor.Accounts.Binder;
using Microsoft.Extensions.Configuration;

namespace Andor.Accounts.ComponentTests;

public class AzureSignalRSelectionTests
{
    [Theory]
    [InlineData("Production", "Endpoint=x", null, true)]
    [InlineData("Production", "", null, false)]
    [InlineData("Development", "Endpoint=x", null, false)]
    [InlineData("Development", "Endpoint=x", "true", true)]
    public void ADevelopmentMachine_UsesAzureSignalR_OnlyWhenAsked(string environment, string connection, string? optIn, bool expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["environment"] = environment,
            [AccountsExtensions.AzureSignalRKey] = connection,
            ["Azure:SignalR:UseInDevelopment"] = optIn,
        }).Build();

        AccountsExtensions.UsesAzureSignalR(configuration).Should().Be(expected);
    }
}
