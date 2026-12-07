using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Andor.ConfigVault.Application;

/// <summary>Creates and reads the certificates kept as <c>certificate</c> secrets.</summary>
public static class VaultCertificates
{
    public const string Signing = "signing";
    public const string Encryption = "encryption";

    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(730);

    /// <summary>A new self-signed certificate for <paramref name="usage"/>, in the format a secret of this kind stores.</summary>
    public static string Create(string name, string usage, DateTimeOffset now)
    {
        using var key = RSA.Create(3072);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            usage == Signing ? X509KeyUsageFlags.DigitalSignature : X509KeyUsageFlags.KeyEncipherment, critical: true));

        using var certificate = request.CreateSelfSigned(now.AddMinutes(-5), now + Lifetime);
        return Convert.ToBase64String(certificate.Export(X509ContentType.Pkcs12));
    }

    /// <summary>When the certificate expires, or null when the value is not a certificate with its private key.</summary>
    public static DateTime? ExpiryOf(string value)
    {
        try
        {
            using var certificate = X509CertificateLoader.LoadPkcs12(Convert.FromBase64String(value), password: null);
            return certificate.HasPrivateKey ? certificate.NotAfter.ToUniversalTime() : null;
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            return null;
        }
    }
}
