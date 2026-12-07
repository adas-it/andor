using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Andor.Identity.Binder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Server;

namespace Andor.Identity.Tests;

public class ServerCertificatesTests
{
    // The same shape ConfigVault generates: base64 of a PKCS#12 file without password.
    private static string Certificate(X509KeyUsageFlags usage)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, critical: true));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(1));
        return Convert.ToBase64String(certificate.Export(X509ContentType.Pkcs12));
    }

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
    public void TheConfiguredCertificates_SignAndEncryptTheTokens()
    {
        var options = Configure(new()
        {
            [ServerCertificates.SigningKey] = Certificate(X509KeyUsageFlags.DigitalSignature),
            [ServerCertificates.EncryptionKey] = Certificate(X509KeyUsageFlags.KeyEncipherment),
        });

        Assert.Single(options.SigningCredentials);
        Assert.Single(options.EncryptionCredentials);
    }

    [Fact]
    public void OnlyOneCertificate_IsRefused()
    {
        var onlySigning = new Dictionary<string, string?>
        {
            [ServerCertificates.SigningKey] = Certificate(X509KeyUsageFlags.DigitalSignature),
        };

        Assert.Throws<InvalidOperationException>(() => Configure(onlySigning));
    }
}
