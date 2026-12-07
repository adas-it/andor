using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Infrastructure;

namespace Andor.ConfigVault.Tests.Application;

public class VaultCertificatesTests
{
    private const string Name = "identity-signing-certificate";

    private readonly FakeRepository _repository = new();
    private readonly FakeProtector _protector = new();

    private static VaultCatalog Catalog()
    {
        var catalog = VaultFixture.Catalog();
        return new VaultCatalog
        {
            Services = catalog.Services,
            Secrets =
            [
                .. catalog.Secrets,
                new VaultSecretDefinition
                {
                    Name = Name, Description = "Signing", Kind = VaultSecretKinds.Certificate,
                    CertificateUsage = VaultCertificates.Signing,
                },
            ],
        };
    }

    private VaultOperatorService Service()
    {
        var time = new FixedTime(VaultFixture.Now);
        var management = new VaultManagementService(_repository, Catalog(), _protector, new VaultTokenCodec(), time);
        return new VaultOperatorService(management, _repository, _protector, Catalog(), time);
    }

    [Fact]
    public async Task MissingCertificates_AreGeneratedOnce_WithTheirExpiry()
    {
        var service = Service();
        await service.SetSecretAsync("users-database", "Server=db;Database=Andor", TestContext.Current.CancellationToken);

        await service.GenerateMissingCertificatesAsync(TestContext.Current.CancellationToken);
        var secret = _repository.Secrets.Single(s => s.Name == Name);
        var generated = secret.CurrentVersionId;
        await service.GenerateMissingCertificatesAsync(TestContext.Current.CancellationToken);

        secret.CurrentVersionId.Should().Be(generated);
        secret.ExpiresAt.Should().BeCloseTo(
            new DateTimeOffset(VaultFixture.Now).UtcDateTime + VaultCertificates.Lifetime, TimeSpan.FromDays(1));
    }

    [Fact]
    public async Task AnUnusedVault_IsLeftForProvisioning()
    {
        await Service().GenerateMissingCertificatesAsync(TestContext.Current.CancellationToken);

        _repository.Secrets.Should().BeEmpty();
    }

    [Fact]
    public void ACertificateValue_MustBeAnUnexpiredCertificate()
    {
        var current = VaultCertificates.Create(Name, VaultCertificates.Signing, DateTimeOffset.UtcNow);
        var expired = VaultCertificates.Create(Name, VaultCertificates.Signing, DateTimeOffset.UtcNow.AddYears(-3));

        VaultCatalog.IsValidValue(VaultSecretKinds.Certificate, current).Should().BeTrue();
        VaultCatalog.IsValidValue(VaultSecretKinds.Certificate, expired).Should().BeFalse();
        VaultCatalog.IsValidValue(VaultSecretKinds.Certificate, "not a certificate").Should().BeFalse();
    }
}
