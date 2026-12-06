using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Infrastructure;

namespace Andor.ConfigVault.Tests.Application;

public class VaultProvisioningServiceTests
{
    private const string ConnectionString = "Server=db;Database=users";

    private readonly FakeRepository _repository = new();
    private readonly VaultTokenCodec _codec = new();

    private static readonly IReadOnlyDictionary<string, string> ValidValues = new Dictionary<string, string>
    {
        ["users-database"] = ConnectionString,
        ["admin-web-client"] = new string('s', 40),
    };

    private static VaultCatalog CatalogWithAnIdleService()
    {
        var catalog = VaultFixture.Catalog();
        catalog.Services.Add(new VaultServiceDefinition { Id = "idle", Name = "Idle" });
        return catalog;
    }

    private VaultProvisioningService Service(VaultCatalog? catalog = null)
        => new(_repository, catalog ?? CatalogWithAnIdleService(), new FakeProtector(), _codec, new FixedTime(VaultFixture.Now));

    [Fact]
    public async Task Provision_ShouldIssueOneCredentialPerServiceThatHasGrantedSecrets()
    {
        var issued = await Service().ProvisionAsync(ValidValues, TestContext.Current.CancellationToken);

        issued.Select(c => c.Service).Should().Equal("users", "identity");
        issued.Should().OnlyContain(c => c.ExpiresAt == VaultFixture.Now + VaultProvisioningService.InitialTokenLifetime);
        issued.Select(c => c.Token).Should().OnlyHaveUniqueItems().And.NotContain(string.Empty);
        _repository.Credentials.Select(c => c.Service).Should().BeEquivalentTo("users", "identity");
        foreach (var credential in issued)
        {
            var stored = _repository.Credentials.Single(c => c.Service == credential.Service);
            stored.Id.Value.Should().Be(credential.Id);
            _codec.Verify(credential.Token, stored.Id, stored.TokenHash).Should().BeTrue();
        }
    }

    [Fact]
    public async Task Provision_ShouldStoreEveryCatalogSecretEncryptedAndCommitOnce()
    {
        _ = await Service().ProvisionAsync(ValidValues, TestContext.Current.CancellationToken);

        _repository.Secrets.Select(s => s.Name).Should().BeEquivalentTo("users-database", "admin-web-client");
        _repository.Versions.Should().HaveCount(2);
        var usersSecret = _repository.Secrets.Single(s => s.Name == "users-database");
        var version = _repository.Versions.Single(v => v.Id == usersSecret.CurrentVersionId);
        new FakeProtector().Unprotect(usersSecret.Id, version.Id, version.ProtectedValue).Should().Be(ConnectionString);
        _repository.Saves.Should().Be(1);
        _repository.Revision.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Provision_WithAServiceThatHasNoSecrets_ShouldNotIssueItACredential()
    {
        var issued = await Service().ProvisionAsync(ValidValues, TestContext.Current.CancellationToken);

        issued.Should().NotContain(c => c.Service == "idle");
        _repository.Credentials.Should().NotContain(c => c.Service == "idle");
    }

    [Fact]
    public async Task Provision_OnAVaultThatIsAlreadyInUse_ShouldFailWithoutChangingIt()
    {
        _repository.Secrets.Add(VaultFixture.Secret());

        var act = () => Service().ProvisionAsync(ValidValues, TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*unused vault*");
        _repository.Credentials.Should().BeEmpty();
        _repository.Saves.Should().Be(0);
    }

    [Fact]
    public async Task Provision_WithMissingUnknownOrInvalidValues_ShouldFailWithoutPrintingValues()
    {
        var values = new Dictionary<string, string>
        {
            ["admin-web-client"] = "too-short-secret-value",
            ["not-in-catalog"] = "do-not-print-me",
        };

        var act = () => Service().ProvisionAsync(values, TestContext.Current.CancellationToken);

        var failure = await act.Should().ThrowAsync<InvalidOperationException>();
        failure.Which.Message.Should().Contain("Missing: [users-database]")
            .And.Contain("Unknown: [not-in-catalog]")
            .And.Contain("Invalid: [admin-web-client (")
            .And.NotContain("do-not-print-me")
            .And.NotContain("too-short-secret-value");
        _repository.Secrets.Should().BeEmpty();
    }
}
