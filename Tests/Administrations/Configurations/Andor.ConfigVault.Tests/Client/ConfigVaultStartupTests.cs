using Andor.ConfigVault.Client;
using Microsoft.Extensions.Configuration;

namespace Andor.ConfigVault.Tests.Client;

public class ConfigVaultStartupTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AddConfigVault_WithoutUrlAndToken_ShouldLeaveConfigurationUntouched()
    {
        var configuration = new ConfigurationManager();
        configuration["Some:Key"] = "test-local-value";
        var sources = ((IConfigurationBuilder)configuration).Sources.Count;

        await configuration.AddConfigVaultAsync(Ct);

        ((IConfigurationBuilder)configuration).Sources.Should().HaveCount(sources);
        configuration["Some:Key"].Should().Be("test-local-value");
    }

    [Theory]
    [InlineData("https://vault.example.invalid", null)]
    [InlineData(null, "cv1.test-fake-token")]
    public async Task AddConfigVault_WithOnlyOneSettingConfigured_ShouldFailStartupWithoutCallingTheVault(string? url, string? token)
    {
        var configuration = new ConfigurationManager();
        if (url is not null)
            configuration["ConfigVault:Url"] = url;
        if (token is not null)
            configuration["ConfigVault:Token"] = token;

        var act = () => configuration.AddConfigVaultAsync(Ct);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*HTTPS ConfigVault:Url*");
    }

    [Fact]
    public async Task AddConfigVault_WithoutConfiguration_ShouldThrow()
    {
        var act = () => ConfigVaultConfigurationExtensions.AddConfigVaultAsync(null!, Ct);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }
}
