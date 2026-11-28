using Andor.ConfigVault.Domain;

namespace Andor.ConfigVault.Tests.Domain;

public class VaultCredentialTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(366)]
    public void Issue_WithExpiryOutsideOneYear_ShouldFail(int days)
    {
        var (result, credential) = VaultCredential.Issue(VaultCredentialId.New(), "users", new byte[32],
            VaultFixture.Now.AddDays(days), VaultFixture.Admin, VaultFixture.Now);

        result.IsFailure.Should().BeTrue();
        credential.Should().BeNull();
    }

    [Fact]
    public void Revoke_Twice_ShouldFailTheSecondTime()
    {
        var credential = VaultFixture.Credential();

        credential.Revoke(VaultFixture.Admin, VaultFixture.Now).IsSuccess.Should().BeTrue();
        credential.Revoke(VaultFixture.Admin, VaultFixture.Now).IsFailure.Should().BeTrue();

        credential.IsActive(VaultFixture.Now).Should().BeFalse();
        VaultFixture.Audits(credential).Select(e => e.Action).Should().Equal("token.issue", "token.revoke");
    }

    [Fact]
    public void IsActive_AfterExpiry_ShouldBeFalse()
    {
        var credential = VaultFixture.Credential(expiresAt: VaultFixture.Now.AddDays(1));

        credential.IsActive(VaultFixture.Now.AddDays(1)).Should().BeFalse();
    }

    [Fact]
    public void MarkUsed_ShouldAuditAsTheService()
    {
        var credential = VaultFixture.Credential();
        credential.ClearEvents();

        credential.MarkUsed(VaultFixture.Now);

        credential.LastUsedAt.Should().Be(VaultFixture.Now);
        VaultFixture.Audits(credential).Should().ContainSingle(e => e.Action == "bootstrap.read" && e.ActorType == VaultActor.Service);
    }
}
