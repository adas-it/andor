using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Infrastructure;

namespace Andor.ConfigVault.Tests.Application;

public class VaultManagementServiceTests
{
    private readonly FakeRepository _repository = new();

    private VaultManagementService Service() => new(_repository, VaultFixture.Catalog(), new FakeProtector(),
        new VaultTokenCodec(), new FixedTime(VaultFixture.Now));

    [Fact]
    public async Task SetValue_FirstTime_ShouldCreateSecretWithCatalogGrantsAndEncryptedVersion()
    {
        var result = await Service().SetValueAsync("users-database",
            new SetVaultSecretValueRequest { Revision = Guid.Empty, Value = "Server=db;Database=users" }, VaultFixture.Admin, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        var secret = _repository.Secrets.Should().ContainSingle().Subject;
        secret.Assignments.Should().ContainSingle(a => a.Service == "users" && a.ConfigurationKey == "Tenants:0:ConnectionString");
        _repository.Versions.Should().ContainSingle().Which.ProtectedValue.Should().NotBe("Server=db;Database=users");
        result.Data!.Revision.Should().NotBe(Guid.Empty);
        result.Data.Secrets.Single(s => s.Name == "users-database").VersionId.Should().Be(secret.CurrentVersionId);
    }

    [Fact]
    public async Task SetValue_WithStaleRevision_ShouldConflict()
    {
        _repository.Revision = Guid.NewGuid();

        var result = await Service().SetValueAsync("users-database",
            new SetVaultSecretValueRequest { Revision = Guid.Empty, Value = "Server=db" }, VaultFixture.Admin, TestContext.Current.CancellationToken);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Conflict);
        _repository.Secrets.Should().BeEmpty();
    }

    [Fact]
    public async Task SetValue_WithValueNotMatchingKind_ShouldBeInvalid()
    {
        var result = await Service().SetValueAsync("admin-web-client",
            new SetVaultSecretValueRequest { Revision = Guid.Empty, Value = "too-short" }, VaultFixture.Admin, TestContext.Current.CancellationToken);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Invalid);
    }

    [Fact]
    public async Task SetAccess_WithKeyUsedByAnotherSecretForSameService_ShouldBeInvalid()
    {
        var service = Service();
        await service.SetValueAsync("users-database", new SetVaultSecretValueRequest { Value = "Server=db" }, VaultFixture.Admin, TestContext.Current.CancellationToken);
        await service.SetValueAsync("admin-web-client",
            new SetVaultSecretValueRequest { Revision = _repository.Revision, Value = new string('x', 40) }, VaultFixture.Admin, TestContext.Current.CancellationToken);

        var result = await service.SetAccessAsync("admin-web-client", new SetVaultSecretAccessRequest
        {
            Revision = _repository.Revision,
            Grants = [new VaultServiceGrant { Service = "users", ConfigurationKey = "Tenants:0:ConnectionString" }],
        }, VaultFixture.Admin, TestContext.Current.CancellationToken);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Invalid);
    }

    [Fact]
    public async Task IssueToken_ForServiceWithoutAssignedValues_ShouldBeInvalid()
    {
        var result = await Service().IssueTokenAsync("users",
            new IssueServiceTokenRequest { ExpiresAt = VaultFixture.Now.AddDays(30) }, VaultFixture.Admin, TestContext.Current.CancellationToken);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Invalid);
        _repository.Credentials.Should().BeEmpty();
    }

    [Fact]
    public async Task IssueToken_ShouldReturnTokenOnceAndStoreOnlyItsHash()
    {
        var service = Service();
        await service.SetValueAsync("users-database", new SetVaultSecretValueRequest { Value = "Server=db" }, VaultFixture.Admin, TestContext.Current.CancellationToken);

        var result = await service.IssueTokenAsync("users",
            new IssueServiceTokenRequest { ExpiresAt = VaultFixture.Now.AddDays(30) }, VaultFixture.Admin, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        var credential = _repository.Credentials.Should().ContainSingle().Subject;
        credential.TokenHash.Should().HaveCount(32);
        result.Data!.Token.Should().StartWith($"cv1.{credential.Id.Value:N}.");
    }
}
