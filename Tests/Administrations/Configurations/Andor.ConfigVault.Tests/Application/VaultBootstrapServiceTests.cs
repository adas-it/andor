using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Infrastructure;

namespace Andor.ConfigVault.Tests.Application;

public class VaultBootstrapServiceTests
{
    private readonly FakeRepository _repository = new();
    private readonly VaultTokenCodec _codec = new();

    private async Task<string> ProvisionUsersAsync()
    {
        var management = new VaultManagementService(_repository, VaultFixture.Catalog(), new FakeProtector(), _codec,
            new FixedTime(VaultFixture.Now));
        await management.SetValueAsync("users-database", new SetVaultSecretValueRequest { Value = "Server=db;Database=users" },
            VaultFixture.Admin, default);
        await management.SetValueAsync("admin-web-client",
            new SetVaultSecretValueRequest { Revision = _repository.Revision, Value = new string('s', 40) }, VaultFixture.Admin, default);
        var issued = await management.IssueTokenAsync("users",
            new IssueServiceTokenRequest { ExpiresAt = VaultFixture.Now.AddDays(30) }, VaultFixture.Admin, default);
        return issued.Data!.Token;
    }

    private VaultBootstrapService Service(DateTime? now = null)
        => new(_repository, new FakeProtector(), _codec, VaultFixture.Catalog(), new FixedTime(now ?? VaultFixture.Now));

    [Fact]
    public async Task Bootstrap_ShouldReturnOnlyTheServicesAssignedValuesDecrypted()
    {
        var token = await ProvisionUsersAsync();
        var credential = await Service().AuthenticateAsync(token, TestContext.Current.CancellationToken);

        var result = await Service().BootstrapAsync(credential!.Id, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Data!.Values.Should().Equal(new Dictionary<string, string> { ["Tenants:0:ConnectionString"] = "Server=db;Database=users" });
        credential.LastUsedAt.Should().Be(VaultFixture.Now);
    }

    [Fact]
    public async Task Bootstrap_ShouldIgnoreSecretsThatLeftTheCatalog()
    {
        var token = await ProvisionUsersAsync();
        var retired = VaultFixture.Secret("retired-queue-send", ("users", "ServiceBus:Queues:Retired:ConnectionString"));
        retired.SetValue(Guid.NewGuid(), "protected", VaultFixture.Admin, VaultFixture.Now);
        _repository.Secrets.Add(retired);
        var credential = await Service().AuthenticateAsync(token, TestContext.Current.CancellationToken);

        var result = await Service().BootstrapAsync(credential!.Id, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Data!.Values.Keys.Should().Equal("Tenants:0:ConnectionString");
    }

    [Fact]
    public async Task Authenticate_WithRevokedToken_ShouldFail()
    {
        var token = await ProvisionUsersAsync();
        _repository.Credentials.Single().Revoke(VaultFixture.Admin, VaultFixture.Now);

        (await Service().AuthenticateAsync(token, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Authenticate_AfterExpiry_ShouldFail()
    {
        var token = await ProvisionUsersAsync();

        (await Service(VaultFixture.Now.AddDays(31)).AuthenticateAsync(token, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Bootstrap_ForRevokedCredential_ShouldBeForbiddenAndAudited()
    {
        await ProvisionUsersAsync();
        var credential = _repository.Credentials.Single();
        credential.Revoke(VaultFixture.Admin, VaultFixture.Now);

        var result = await Service().BootstrapAsync(credential.Id, TestContext.Current.CancellationToken);

        result.Errors.Should().ContainSingle(e => e.Code == VaultErrorCodes.Forbidden);
        _repository.DirectAudits.Should().ContainSingle(e => e.Outcome == "denied");
    }
}
