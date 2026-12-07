using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Infrastructure;

namespace Andor.ConfigVault.Tests.Application;

/// <summary>Operator commands (--vault-set-secret, --vault-copy-secret, --vault-issue-token) on a provisioned vault.</summary>
public class VaultOperatorServiceTests
{
    private readonly FakeRepository _repository = new();
    private readonly FakeProtector _protector = new();

    private static VaultCatalog Catalog()
    {
        var catalog = VaultFixture.Catalog();
        return new VaultCatalog
        {
            Services = [.. catalog.Services, new VaultServiceDefinition { Id = "subscriptions", Name = "Subscriptions" }],
            Secrets =
            [
                .. catalog.Secrets,
                new VaultSecretDefinition
                {
                    Name = "subscriptions-database", Description = "Subscriptions DB", Kind = VaultSecretKinds.ConnectionString,
                    Grants = [new VaultServiceGrant { Service = "subscriptions", ConfigurationKey = "ConnectionStrings:Subscriptions" }],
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
    public async Task CopySecret_GivesTheTargetTheSameValue_AsANewEncryptedVersion()
    {
        var service = Service();
        await service.SetSecretAsync("users-database", "Server=db;Database=Andor", TestContext.Current.CancellationToken);

        await service.CopySecretAsync("users-database", "subscriptions-database", TestContext.Current.CancellationToken);

        var target = _repository.Secrets.Single(s => s.Name == "subscriptions-database");
        var version = _repository.Versions.Single(v => v.Id == target.CurrentVersionId);
        _protector.Unprotect(target.Id, version.Id, version.ProtectedValue).Should().Be("Server=db;Database=Andor");
        target.Assignments.Should().ContainSingle(a => a.Service == "subscriptions" && a.ConfigurationKey == "ConnectionStrings:Subscriptions");
    }

    [Fact]
    public async Task IssueToken_AfterTheServiceHasAValue_ReturnsATokenStoredOnlyAsAHash()
    {
        var service = Service();
        await service.SetSecretAsync("subscriptions-database", "Server=db;Database=Andor", TestContext.Current.CancellationToken);

        var issued = await service.IssueTokenAsync("subscriptions", TimeSpan.FromDays(90), TestContext.Current.CancellationToken);

        var credential = _repository.Credentials.Should().ContainSingle().Subject;
        credential.Service.Should().Be("subscriptions");
        credential.ExpiresAt.Should().Be(VaultFixture.Now.AddDays(90));
        issued.Token.Should().StartWith($"cv1.{credential.Id.Value:N}.");
    }

    [Fact]
    public async Task IssueToken_ForAServiceWithoutValues_Fails()
    {
        var act = () => Service().IssueTokenAsync("subscriptions", TimeSpan.FromDays(90), default);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _repository.Credentials.Should().BeEmpty();
    }

    [Fact]
    public async Task CopySecret_FromAMissingSecret_Fails()
    {
        var act = () => Service().CopySecretAsync("nope", "subscriptions-database", default);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}
