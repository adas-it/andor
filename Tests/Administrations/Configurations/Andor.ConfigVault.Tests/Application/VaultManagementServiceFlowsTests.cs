using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Infrastructure;

namespace Andor.ConfigVault.Tests.Application;

public class VaultManagementServiceFlowsTests
{
    private const string UsersKey = "Tenants:0:ConnectionString";

    private readonly FakeRepository _repository = new();

    private VaultManagementService Service() => new(_repository, VaultFixture.Catalog(), new FakeProtector(),
        new VaultTokenCodec(), new FixedTime(VaultFixture.Now));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task SeedUsersSecretAsync(VaultManagementService service)
    {
        var seeded = await service.SetValueAsync("users-database",
            new SetVaultSecretValueRequest { Revision = _repository.Revision, Value = "Server=db;Database=users" }, VaultFixture.Admin, Ct);
        seeded.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Read_WithoutAnyValue_ShouldListCatalogSecretsWithoutVersionAndWithDefaultGrants()
    {
        var result = await Service().ReadAsync(Ct);

        result.IsSuccess.Should().BeTrue();
        result.Data!.Secrets.Should().HaveCount(2);
        result.Data.Secrets.Should().OnlyContain(s => s.VersionId == null && s.UpdatedAt == null && s.UpdatedBy == null);
        result.Data.Secrets.Single(s => s.Name == "users-database").Grants
            .Should().ContainSingle(g => g.Service == "users" && g.ConfigurationKey == UsersKey);
        result.Data.Credentials.Should().BeEmpty();
    }

    [Fact]
    public async Task Read_ShouldOrderCredentialsByServiceThenNewestFirst()
    {
        _repository.Credentials.Add(VaultFixture.Credential("users"));
        _repository.Credentials.Add(VaultFixture.Credential("identity"));
        var (_, newer) = VaultCredential.Issue(VaultCredentialId.New(), "users", new byte[32],
            VaultFixture.Now.AddDays(60), VaultFixture.Admin, VaultFixture.Now.AddHours(1));
        _repository.Credentials.Add(newer!);

        var result = await Service().ReadAsync(Ct);

        result.Data!.Credentials.Select(c => c.Service).Should().Equal("identity", "users", "users");
        result.Data.Credentials.Where(c => c.Service == "users").Select(c => c.IssuedAt)
            .Should().BeInDescendingOrder();
    }

    [Fact]
    public async Task SetValue_ForASecretTheCatalogDoesNotDeclare_ShouldBeNotFound()
    {
        var result = await Service().SetValueAsync("not-declared",
            new SetVaultSecretValueRequest { Revision = Guid.Empty, Value = "test-secret-value" }, VaultFixture.Admin, Ct);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.NotFound);
        _repository.Secrets.Should().BeEmpty();
    }

    [Fact]
    public async Task SetValue_OnAnExistingSecret_ShouldAddANewVersionAndMakeItCurrent()
    {
        var service = Service();
        await SeedUsersSecretAsync(service);
        var firstVersion = _repository.Secrets.Single().CurrentVersionId;

        var result = await service.SetValueAsync("users-database",
            new SetVaultSecretValueRequest { Revision = _repository.Revision, Value = "Server=other;Database=users" }, VaultFixture.Admin, Ct);

        result.IsSuccess.Should().BeTrue();
        _repository.Versions.Should().HaveCount(2);
        var secret = _repository.Secrets.Should().ContainSingle().Subject;
        secret.CurrentVersionId.Should().NotBe(firstVersion);
        result.Data!.Secrets.Single(s => s.Name == "users-database").VersionId.Should().Be(secret.CurrentVersionId);
    }

    [Fact]
    public async Task SetValue_WhenTheSaveLosesTheRace_ShouldConflict()
    {
        _repository.SaveSucceeds = false;

        var result = await Service().SetValueAsync("users-database",
            new SetVaultSecretValueRequest { Revision = Guid.Empty, Value = "Server=db;Database=users" }, VaultFixture.Admin, Ct);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Conflict);
    }

    [Fact]
    public async Task SetAccess_ForASecretTheCatalogDoesNotDeclare_ShouldBeNotFound()
    {
        var result = await Service().SetAccessAsync("not-declared", new SetVaultSecretAccessRequest(), VaultFixture.Admin, Ct);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.NotFound);
    }

    [Fact]
    public async Task SetAccess_WithAServiceTheCatalogDoesNotInstall_ShouldBeInvalid()
    {
        var service = Service();
        await SeedUsersSecretAsync(service);

        var result = await service.SetAccessAsync("users-database", new SetVaultSecretAccessRequest
        {
            Revision = _repository.Revision,
            Grants = [new VaultServiceGrant { Service = "ghost", ConfigurationKey = "Some:Key" }],
        }, VaultFixture.Admin, Ct);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Invalid);
    }

    [Fact]
    public async Task SetAccess_BeforeTheSecretHasAValue_ShouldBeInvalid()
    {
        var result = await Service().SetAccessAsync("users-database", new SetVaultSecretAccessRequest
        {
            Revision = Guid.Empty,
            Grants = [new VaultServiceGrant { Service = "users", ConfigurationKey = UsersKey }],
        }, VaultFixture.Admin, Ct);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Invalid);
    }

    [Fact]
    public async Task SetAccess_ShouldReplaceTheCompleteSetOfGrants()
    {
        var service = Service();
        await SeedUsersSecretAsync(service);

        var result = await service.SetAccessAsync("users-database", new SetVaultSecretAccessRequest
        {
            Revision = _repository.Revision,
            Grants = [new VaultServiceGrant { Service = "identity", ConfigurationKey = "Identity:Database" }],
        }, VaultFixture.Admin, Ct);

        result.IsSuccess.Should().BeTrue();
        result.Data!.Secrets.Single(s => s.Name == "users-database").Grants
            .Should().ContainSingle(g => g.Service == "identity" && g.ConfigurationKey == "Identity:Database");
        _repository.Secrets.Single().Assignments.Should().NotContain(a => a.Service == "users");
    }

    [Fact]
    public async Task IssueToken_ForAServiceTheCatalogDoesNotInstall_ShouldBeNotFound()
    {
        var result = await Service().IssueTokenAsync("ghost",
            new IssueServiceTokenRequest { ExpiresAt = VaultFixture.Now.AddDays(30) }, VaultFixture.Admin, Ct);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.NotFound);
    }

    [Fact]
    public async Task IssueToken_WithAnExpiryInThePast_ShouldBeInvalidAndStoreNothing()
    {
        var service = Service();
        await SeedUsersSecretAsync(service);

        var result = await service.IssueTokenAsync("users",
            new IssueServiceTokenRequest { ExpiresAt = VaultFixture.Now.AddDays(-1) }, VaultFixture.Admin, Ct);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Invalid);
        _repository.Credentials.Should().BeEmpty();
    }

    [Fact]
    public async Task IssueToken_WhenTheSaveLosesTheRace_ShouldConflictAndNotReturnAToken()
    {
        var service = Service();
        await SeedUsersSecretAsync(service);
        _repository.SaveSucceeds = false;

        var result = await service.IssueTokenAsync("users",
            new IssueServiceTokenRequest { ExpiresAt = VaultFixture.Now.AddDays(30) }, VaultFixture.Admin, Ct);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Conflict);
        result.Data.Should().BeNull();
    }

    [Fact]
    public async Task RevokeToken_ForAnUnknownCredential_ShouldBeNotFound()
    {
        var result = await Service().RevokeTokenAsync(Guid.NewGuid(), VaultFixture.Admin, Ct);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.NotFound);
    }

    [Fact]
    public async Task RevokeToken_ShouldMarkTheCredentialRevokedAndReturnTheView()
    {
        var credential = VaultFixture.Credential();
        _repository.Credentials.Add(credential);

        var result = await Service().RevokeTokenAsync(credential.Id.Value, VaultFixture.Admin, Ct);

        result.IsSuccess.Should().BeTrue();
        credential.RevokedAt.Should().Be(VaultFixture.Now);
        result.Data!.Credentials.Should().ContainSingle(c => c.Id == credential.Id.Value && c.RevokedAt == VaultFixture.Now);
    }

    [Fact]
    public async Task RevokeToken_Twice_ShouldConflict()
    {
        var credential = VaultFixture.Credential();
        _repository.Credentials.Add(credential);
        var service = Service();
        await service.RevokeTokenAsync(credential.Id.Value, VaultFixture.Admin, Ct);

        var result = await service.RevokeTokenAsync(credential.Id.Value, VaultFixture.Admin, Ct);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Conflict);
    }

    [Fact]
    public async Task RevokeToken_WhenTheSaveLosesTheRace_ShouldConflict()
    {
        var credential = VaultFixture.Credential();
        _repository.Credentials.Add(credential);
        _repository.SaveSucceeds = false;

        var result = await Service().RevokeTokenAsync(credential.Id.Value, VaultFixture.Admin, Ct);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Conflict);
    }
}
