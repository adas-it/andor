using Andor.ConfigVault.Domain;

namespace Andor.ConfigVault.Tests.Domain;

public class VaultSecretAssignmentsTests
{
    [Fact]
    public void Create_WithInvalidName_ShouldFail()
    {
        var (result, secret) = VaultSecret.Create("Users DB", [("users", "Tenants:0:ConnectionString")], VaultFixture.Admin, VaultFixture.Now);

        result.IsFailure.Should().BeTrue();
        secret.Should().BeNull();
    }

    [Theory]
    [InlineData("ConnectionStrings__Default")]
    [InlineData("ConfigVault:Token")]
    [InlineData("a::b")]
    [InlineData("")]
    public void SetAssignments_WithInvalidKey_ShouldFail(string key)
    {
        var secret = VaultFixture.Secret();

        var result = secret.SetAssignments([("users", key)], VaultFixture.Admin, VaultFixture.Now);

        result.IsFailure.Should().BeTrue();
        secret.Assignments.Should().ContainSingle(a => a.ConfigurationKey == "Tenants:0:ConnectionString");
    }

    [Fact]
    public void SetAssignments_WithSameServiceTwice_ShouldFail()
    {
        var secret = VaultFixture.Secret();

        var result = secret.SetAssignments([("users", "A:B"), ("users", "C:D")], VaultFixture.Admin, VaultFixture.Now);

        result.IsFailure.Should().BeTrue();
    }

    [Fact]
    public void SetAssignments_ShouldDiffAndRaiseAudit()
    {
        var secret = VaultFixture.Secret("shared", ("users", "A:Old"), ("identity", "B:Key"));
        var users = secret.Assignments.Single(a => a.Service == "users");

        var result = secret.SetAssignments([("users", "A:New"), ("accounts", "C:Key")], VaultFixture.Admin, VaultFixture.Now);

        result.IsSuccess.Should().BeTrue();
        secret.Assignments.Select(a => (a.Service, a.ConfigurationKey)).Should()
            .BeEquivalentTo([("users", "A:New"), ("accounts", "C:Key")]);
        secret.Assignments.Should().Contain(users, "existing rows keep their identity");
        VaultFixture.Audits(secret).Should().ContainSingle(e => e.Action == "secret.access.set" && e.Resource == "shared");
    }
}
