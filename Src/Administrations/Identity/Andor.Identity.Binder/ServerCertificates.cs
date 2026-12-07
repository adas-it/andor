using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Identity.Binder;

/// <summary>
/// The certificates that sign and encrypt the tokens come from ConfigVault. Without them (standalone run, or a vault that
/// has not generated them yet) the development certificates are used, which do not survive a new container.
/// </summary>
public static class ServerCertificates
{
    public const string SigningKey = "IdentityCertificates:Signing";
    public const string EncryptionKey = "IdentityCertificates:Encryption";

    public static bool AreConfigured(IConfiguration configuration)
        => !string.IsNullOrEmpty(configuration[SigningKey]) || !string.IsNullOrEmpty(configuration[EncryptionKey]);

    public static OpenIddictServerBuilder AddServerCertificates(this OpenIddictServerBuilder server, IConfiguration configuration)
        => AreConfigured(configuration)
            ? server.AddSigningCertificate(Load(configuration, SigningKey))
                .AddEncryptionCertificate(Load(configuration, EncryptionKey))
            : server.AddDevelopmentSigningCertificate()
                .AddDevelopmentEncryptionCertificate();

    private static X509Certificate2 Load(IConfiguration configuration, string key)
        => configuration[key] is { Length: > 0 } value
            ? X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(value), password: null)
            : throw new InvalidOperationException($"{key} is missing: configure both Identity certificates or neither.");
}
