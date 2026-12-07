using Andor.ConfigVault.Application;
using Andor.ConfigVault.Binder;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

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
    public async Task Provisioning_GeneratesACertificateLeftOutOfTheFile()
    {
        var provisioning = new VaultProvisioningService(_repository, Catalog(), _protector, new VaultTokenCodec(),
            new FixedTime(VaultFixture.Now));

        await provisioning.ProvisionAsync(new Dictionary<string, string>
        {
            ["users-database"] = "Server=db;Database=users",
            ["admin-web-client"] = new string('s', 40),
        }, TestContext.Current.CancellationToken);

        _repository.Secrets.Single(s => s.Name == Name).ExpiresAt.Should().NotBeNull();
    }

    [Fact]
    public async Task SettingSomethingElseAsACertificate_IsRefused()
    {
        var act = () => Service().SetSecretAsync(Name, "not a certificate", TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*PKCS#12*");
    }

    [Fact]
    public void OnlyCertificates_MayAskToBeGenerated()
    {
        var catalog = Catalog();
        catalog.Secrets[0].CertificateUsage = VaultCertificates.Signing;

        catalog.Invoking(c => c.Validate()).Should().Throw<InvalidOperationException>().WithMessage("*certificate usage*");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GeneratingAtStartup_NeverStopsTheVault(bool fails)
    {
        var vault = new StartupOperator(fails);
        var services = new ServiceCollection().AddLogging().AddSingleton<IVaultOperatorService>(vault).BuildServiceProvider();

        await services.GenerateMissingCertificatesAsync(TestContext.Current.CancellationToken);

        vault.Called.Should().BeTrue();
    }

    private sealed class StartupOperator(bool fails) : IVaultOperatorService
    {
        public bool Called { get; private set; }

        public Task GenerateMissingCertificatesAsync(CancellationToken cancellationToken)
        {
            Called = true;
            return fails ? Task.FromException(new InvalidOperationException("database unavailable")) : Task.CompletedTask;
        }

        public Task SetSecretAsync(string name, string value, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task CopySecretAsync(string source, string target, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<VaultCredentialIssuedResponse> IssueTokenAsync(string service, TimeSpan lifetime,
            CancellationToken cancellationToken) => throw new NotSupportedException();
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
