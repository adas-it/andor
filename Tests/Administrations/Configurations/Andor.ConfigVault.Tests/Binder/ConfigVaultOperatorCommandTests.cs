using Andor.ConfigVault.Application;
using Andor.ConfigVault.Binder;
using Andor.ConfigVault.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Andor.ConfigVault.Tests.Binder;

public sealed class ConfigVaultOperatorCommandTests : IDisposable
{
    private readonly Mock<IVaultOperatorService> _operator = new();
    private readonly Mock<IVaultProvisioningService> _provisioning = new();
    private readonly List<string> _files = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ServiceProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_operator.Object);
        services.AddSingleton(_provisioning.Object);
        return services.BuildServiceProvider();
    }

    public void Dispose()
    {
        foreach (var file in _files.Where(File.Exists))
            File.Delete(file);
    }

    private string WriteFile(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"andor-configvault-provision-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, content);
        _files.Add(path);
        return path;
    }

    [Fact]
    public async Task Provision_ShouldPassTheFileValuesToTheServiceAndPrintOneTokenPerService()
    {
        IReadOnlyDictionary<string, string>? received = null;
        _provisioning.Setup(p => p.ProvisionAsync(It.IsAny<IReadOnlyDictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyDictionary<string, string>, CancellationToken>((values, _) => received = values)
            .ReturnsAsync(new List<VaultCredentialIssuedResponse>
            {
                new(Guid.NewGuid(), "users", "cv1.test-users-token", VaultFixture.Now),
                new(Guid.NewGuid(), "identity", "cv1.test-identity-token", VaultFixture.Now),
            });
        var output = new StringWriter();
        var file = WriteFile("""{ "users-database": "test-secret-value" }""");

        await Provider().ProvisionConfigVaultAsync(file, output, Ct);

        received.Should().ContainSingle().Which.Should().Be(new KeyValuePair<string, string>("users-database", "test-secret-value"));
        output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Should().Equal("users: cv1.test-users-token", "identity: cv1.test-identity-token");
    }

    [Fact]
    public async Task Provision_WithAFileThatIsNotAnObject_ShouldFailWithoutProvisioning()
    {
        var file = WriteFile("null");

        var act = () => Provider().ProvisionConfigVaultAsync(file, new StringWriter(), Ct);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*JSON object*");
        _provisioning.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Provision_WithoutAnOutput_ShouldThrow()
    {
        var act = () => Provider().ProvisionConfigVaultAsync("unused.json", null!, Ct);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task SetSecret_ShouldReadTheValueFromInputWithoutTheTrailingNewline()
    {
        await Provider().RunVaultOperatorCommandAsync(["--vault-set-secret", "users-database"],
            new StringReader("test-secret-value\r\n"), new StringWriter(), Ct);

        _operator.Verify(o => o.SetSecretAsync("users-database", "test-secret-value", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CopySecret_ShouldCopyFromSourceToTarget()
    {
        await Provider().RunVaultOperatorCommandAsync(["--vault-copy-secret", "source-secret", "target-secret"],
            TextReader.Null, new StringWriter(), Ct);

        _operator.Verify(o => o.CopySecretAsync("source-secret", "target-secret", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("--vault-issue-token,users", 90)]
    [InlineData("--vault-issue-token,users,30", 30)]
    public async Task IssueToken_ShouldWriteOnlyTheTokenAndDefaultToNinetyDays(string commandLine, int expectedDays)
    {
        _operator.Setup(o => o.IssueTokenAsync("users", TimeSpan.FromDays(expectedDays), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VaultCredentialIssuedResponse(Guid.NewGuid(), "users", "cv1.test-token", VaultFixture.Now));
        var output = new StringWriter();

        await Provider().RunVaultOperatorCommandAsync(commandLine.Split(','), TextReader.Null, output, Ct);

        output.ToString().Should().Be("cv1.test-token");
    }

    [Theory]
    [InlineData("--vault-set-secret")]
    [InlineData("--vault-copy-secret,only-source")]
    [InlineData("--vault-issue-token, ")]
    public async Task Command_WithAMissingArgument_ShouldExplainTheUsage(string commandLine)
    {
        var act = () => Provider().RunVaultOperatorCommandAsync(commandLine.Split(','), TextReader.Null, new StringWriter(), Ct);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("Usage: --vault-*needs argument #*");
        _operator.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Command_ThatIsUnknown_ShouldBeRejected()
    {
        var act = () => Provider().RunVaultOperatorCommandAsync(["--vault-unknown"], TextReader.Null, new StringWriter(), Ct);

        await act.Should().ThrowAsync<ArgumentException>().WithMessage("Unknown vault command '--vault-unknown'.");
    }
}
