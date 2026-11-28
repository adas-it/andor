using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;

namespace Andor.ConfigVault.Tests.Application;

public class VaultCatalogTests
{
    [Fact]
    public void Validate_WithValidCatalog_ShouldPass()
        => VaultFixture.Catalog().Invoking(c => c.Validate()).Should().NotThrow();

    [Fact]
    public void Validate_WithSameKeyTwiceForAService_ShouldThrow()
    {
        var catalog = VaultFixture.Catalog();
        catalog.Secrets[1].Grants.Add(new VaultServiceGrant { Service = "users", ConfigurationKey = "tenants:0:connectionstring" });

        catalog.Invoking(c => c.Validate()).Should().Throw<InvalidOperationException>().WithMessage("*same configuration key*");
    }

    [Fact]
    public void Validate_WithUnknownService_ShouldThrow()
    {
        var catalog = VaultFixture.Catalog();
        catalog.Secrets[0].Grants.Add(new VaultServiceGrant { Service = "ghost", ConfigurationKey = "A:B" });

        catalog.Invoking(c => c.Validate()).Should().Throw<InvalidOperationException>().WithMessage("*ghost*");
    }

    [Theory]
    [InlineData(VaultSecretKinds.ConnectionString, "Server=localhost;Database=x;Trusted_Connection=True", true)]
    [InlineData(VaultSecretKinds.ConnectionString, "Database=x", false)]
    [InlineData(VaultSecretKinds.ServiceBus, "Endpoint=sb://ns.servicebus.windows.net/;SharedAccessKeyName=n;SharedAccessKey=k", true)]
    [InlineData(VaultSecretKinds.ServiceBus, "Endpoint=https://ns/;SharedAccessKey=k", false)]
    [InlineData(VaultSecretKinds.ServiceBus, "REPLACE_WITH_YOUR_CONNECTION_STRING", false)]
    [InlineData(VaultSecretKinds.ClientSecret, "0123456789abcdef0123456789abcdef", true)]
    [InlineData(VaultSecretKinds.ClientSecret, "dev-only-andor-admin-web-secret", false)]
    [InlineData(VaultSecretKinds.Text, " ", false)]
    [InlineData("unknown", "value", false)]
    public void IsValidValue_ShouldMatchKind(string kind, string value, bool expected)
        => VaultCatalog.IsValidValue(kind, value).Should().Be(expected);
}
