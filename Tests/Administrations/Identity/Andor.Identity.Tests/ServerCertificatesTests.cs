using Andor.ConfigVault.Application;
using Andor.Identity.Binder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Server;

namespace Andor.Identity.Tests;

public class ServerCertificatesTests
{
    private static OpenIddictServerOptions Configure(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddOpenIddict().AddServer(server => server.AddServerCertificates(configuration));

        var options = new OpenIddictServerOptions();
        foreach (var configure in services.BuildServiceProvider().GetServices<IConfigureOptions<OpenIddictServerOptions>>())
            configure.Configure(options);
        return options;
    }

    [Fact]
    public void TheCertificatesGeneratedByTheVault_SignAndEncryptTheTokens()
    {
        var options = Configure(new()
        {
            [ServerCertificates.SigningKey] =
                VaultCertificates.Create("signing", VaultCertificates.Signing, DateTimeOffset.UtcNow),
            [ServerCertificates.EncryptionKey] =
                VaultCertificates.Create("encryption", VaultCertificates.Encryption, DateTimeOffset.UtcNow),
        });

        Assert.Single(options.SigningCredentials);
        Assert.Single(options.EncryptionCredentials);
    }

    [Fact]
    public void OnlyOneCertificate_IsRefused()
    {
        var onlySigning = new Dictionary<string, string?>
        {
            [ServerCertificates.SigningKey] =
                VaultCertificates.Create("signing", VaultCertificates.Signing, DateTimeOffset.UtcNow),
        };

        Assert.Throws<InvalidOperationException>(() => Configure(onlySigning));
    }
}
