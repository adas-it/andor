using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Infrastructure;

namespace Andor.ConfigVault.Tests.Infrastructure;

public class VaultTokenCodecTests
{
    private readonly VaultTokenCodec _codec = new();

    [Fact]
    public void Issue_ShouldRoundTrip()
    {
        var id = VaultCredentialId.New();

        var issued = _codec.Issue(id);

        issued.Token.Should().StartWith("cv1.").And.HaveLength(80);
        issued.Hash.Should().HaveCount(32);
        _codec.TryReadId(issued.Token, out var read).Should().BeTrue();
        read.Should().Be(id);
        _codec.Verify(issued.Token, id, issued.Hash).Should().BeTrue();
    }

    [Fact]
    public void Verify_WithTamperedToken_ShouldFail()
    {
        var id = VaultCredentialId.New();
        var issued = _codec.Issue(id);
        var last = issued.Token[^2];
        var tampered = issued.Token[..^2] + (last == 'A' ? 'B' : 'A') + issued.Token[^1];

        _codec.Verify(tampered, id, issued.Hash).Should().BeFalse();
    }

    [Fact]
    public void Verify_WithOtherCredentialId_ShouldFail()
    {
        var issued = _codec.Issue(VaultCredentialId.New());

        _codec.Verify(issued.Token, VaultCredentialId.New(), issued.Hash).Should().BeFalse();
    }

    [Theory]
    [InlineData("")]
    [InlineData("cv2.00000000000000000000000000000000.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("cv1.not-a-guid-not-a-guid-not-a-guid.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("cv1.00000000000000000000000000000000.AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void TryReadId_WithMalformedToken_ShouldFail(string token)
        => _codec.TryReadId(token, out _).Should().BeFalse();
}
