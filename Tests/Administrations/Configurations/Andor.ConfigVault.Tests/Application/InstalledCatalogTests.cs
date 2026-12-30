using Andor.ConfigVault.Application;
using Microsoft.Extensions.Configuration;

namespace Andor.ConfigVault.Tests.Application;

/// <summary>The catalog deployed with the service (its appsettings.json), not the one of the fixture.</summary>
public class InstalledCatalogTests
{
    private static VaultCatalog Installed()
        => new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "configvault.appsettings.json"))
            .Build().GetSection(VaultCatalog.SectionName).Get<VaultCatalog>()!;

    [Fact]
    public void Validate_ShouldPass()
        => Installed().Invoking(c => c.Validate()).Should().NotThrow();

    [Fact]
    public void WebPushPublicKey_ShouldReachCommunicationsUnderTheKeyItReads()
        => Installed().FindSecret("web-push-public-key")!.Grants.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new { Service = "communications", ConfigurationKey = "WebPush:PublicKey" });
}
