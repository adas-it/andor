using Andor.ConfigVault.Domain;

namespace Andor.ConfigVault.Tests.Domain;

public class VaultSecretSetValueTests
{
    [Fact]
    public void SetValue_ShouldPointToNewVersionAndRaiseAuditWithoutValue()
    {
        var secret = VaultFixture.Secret();
        var versionId = VaultSecretVersion.NewId();

        var version = secret.SetValue(versionId, "cipher-text", VaultFixture.Admin, VaultFixture.Now);

        version.Id.Should().Be(versionId);
        version.SecretId.Should().Be(secret.Id);
        secret.CurrentVersionId.Should().Be(versionId);
        secret.UpdatedBy.Should().Be("admin");
        var audit = VaultFixture.Audits(secret).Should().ContainSingle().Subject;
        audit.Action.Should().Be("secret.value.set");
        audit.ActorType.Should().Be(VaultActor.User);
        System.Text.Json.JsonSerializer.Serialize(audit).Should().NotContain("cipher-text");
    }
}
