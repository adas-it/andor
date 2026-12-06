using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Andor.ConfigVault.Tests.Binder;

/// <summary>
/// Generates throwaway self-signed certificates (obviously fake, test only) in a temp folder.
/// The validity windows are fixed dates, so results do not depend on the current date.
/// </summary>
public sealed class VaultCertificateFixture : IDisposable
{
    private static readonly DateTimeOffset Past = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset FarFuture = new(2999, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public VaultCertificateFixture()
    {
        Directory = Path.Combine(Path.GetTempPath(), "andor-configvault-tests-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        Valid = Write("valid", 3072, Past, FarFuture);
        Expired = Write("expired", 3072, Past, new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero));
        NotYetValid = Write("future", 3072, new DateTimeOffset(2998, 1, 1, 0, 0, 0, TimeSpan.Zero), FarFuture);
        Weak = Write("weak", 2048, Past, FarFuture);
    }

    public string Directory { get; }

    public (string Certificate, string PrivateKey) Valid { get; }

    public (string Certificate, string PrivateKey) Expired { get; }

    public (string Certificate, string PrivateKey) NotYetValid { get; }

    public (string Certificate, string PrivateKey) Weak { get; }

    public void Dispose()
    {
        if (System.IO.Directory.Exists(Directory))
            System.IO.Directory.Delete(Directory, recursive: true);
    }

    private (string Certificate, string PrivateKey) Write(string name, int keySize, DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        using var rsa = RSA.Create(keySize);
        var request = new CertificateRequest("CN=test-vault", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(notBefore, notAfter);
        var certificatePath = Path.Combine(Directory, name + ".crt.pem");
        var keyPath = Path.Combine(Directory, name + ".key.pem");
        File.WriteAllText(certificatePath, certificate.ExportCertificatePem());
        File.WriteAllText(keyPath, rsa.ExportPkcs8PrivateKeyPem());
        return (certificatePath, keyPath);
    }
}
