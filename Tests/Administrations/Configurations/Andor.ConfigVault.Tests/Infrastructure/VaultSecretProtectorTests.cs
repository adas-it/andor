using System.Security.Cryptography;
using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Infrastructure;
using Microsoft.AspNetCore.DataProtection;

namespace Andor.ConfigVault.Tests.Infrastructure;

public class VaultSecretProtectorTests
{
    private readonly VaultSecretProtector _protector = new(new EphemeralDataProtectionProvider());

    [Fact]
    public void Protect_ShouldNotExposeTheValueAndUnprotectShouldRestoreIt()
    {
        var secretId = VaultSecretId.New();
        var versionId = Guid.NewGuid();

        var protectedValue = _protector.Protect(secretId, versionId, "test-secret-value");

        protectedValue.Should().NotContain("test-secret-value");
        _protector.Unprotect(secretId, versionId, protectedValue).Should().Be("test-secret-value");
    }

    [Fact]
    public void Unprotect_WithAnotherVersionOrSecret_ShouldFail()
    {
        var secretId = VaultSecretId.New();
        var versionId = Guid.NewGuid();
        var protectedValue = _protector.Protect(secretId, versionId, "test-secret-value");

        var otherVersion = () => _protector.Unprotect(secretId, Guid.NewGuid(), protectedValue);
        var otherSecret = () => _protector.Unprotect(VaultSecretId.New(), versionId, protectedValue);

        otherVersion.Should().Throw<CryptographicException>();
        otherSecret.Should().Throw<CryptographicException>();
    }
}
