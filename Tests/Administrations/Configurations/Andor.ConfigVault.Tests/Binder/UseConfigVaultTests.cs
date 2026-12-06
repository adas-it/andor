using System.Security.Claims;
using Andor.ConfigVault.Application;
using Andor.ConfigVault.Binder;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;

namespace Andor.ConfigVault.Tests.Binder;

public class UseConfigVaultTests(VaultCertificateFixture certificates) : IClassFixture<VaultCertificateFixture>
{
    private const string OpenIddictScheme = "OpenIddict.Validation.AspNetCore";
    private const string SelectorScheme = "ConfigVaultSelector";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Dictionary<string, string?> Settings((string Certificate, string PrivateKey)? certificate = null) => new()
    {
        ["ConnectionStrings:configvault"] = "Server=test-server;Database=test-vault",
        ["ConfigVault:Encryption:CertificatePath"] = (certificate ?? certificates.Valid).Certificate,
        ["ConfigVault:Encryption:PrivateKeyPath"] = (certificate ?? certificates.Valid).PrivateKey,
        ["ConfigVault:Encryption:KeyRingPath"] = Path.Combine(certificates.Directory, "keys-" + Guid.NewGuid().ToString("N")),
        ["ConfigVault:Catalog:Services:0:Id"] = "users",
        ["ConfigVault:Catalog:Services:0:Name"] = "Users",
        ["ConfigVault:Catalog:Secrets:0:Name"] = "users-database",
        ["ConfigVault:Catalog:Secrets:0:Description"] = "Users database",
        ["ConfigVault:Catalog:Secrets:0:Kind"] = VaultSecretKinds.ConnectionString,
        ["ConfigVault:Catalog:Secrets:0:Grants:0:Service"] = "users",
        ["ConfigVault:Catalog:Secrets:0:Grants:0:ConfigurationKey"] = "Tenants:0:ConnectionString",
        ["ServiceBus:TopicName"] = "test-topic",
        ["ServiceBus:ConnectionString"] = "Endpoint=sb://test.example.invalid/;SharedAccessKeyName=test;SharedAccessKey=test-fake-key",
    };

    // The empty builder reads no environment variables, user secrets or files: only the settings given here.
    private static WebApplicationBuilder Builder(Dictionary<string, string?> settings)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddLogging();
        return builder;
    }

    private static ClaimsPrincipal Principal(bool authenticated = true, string? scope = VaultPermissions.Scope, params string[] roles)
    {
        var identity = authenticated ? new ClaimsIdentity("test") : new ClaimsIdentity();
        identity.AddClaims(roles.Select(role => new Claim(ClaimTypes.Role, role)));
        var principal = new ClaimsPrincipal(identity);
        return scope is null ? principal : principal.SetScopes(scope);
    }

    [Fact]
    public void UseConfigVault_WithoutTheVaultConnectionString_ShouldFail()
    {
        var settings = Settings();
        settings.Remove("ConnectionStrings:configvault");

        var act = () => Builder(settings).UseConfigVault();

        act.Should().Throw<InvalidOperationException>().WithMessage("*ConnectionStrings:configvault*");
    }

    [Fact]
    public void UseConfigVault_WithAnInvalidCatalog_ShouldFailAtStartup()
    {
        var settings = Settings();
        settings["ConfigVault:Catalog:Services:1:Id"] = "users";
        settings["ConfigVault:Catalog:Services:1:Name"] = "Duplicate";

        var act = () => Builder(settings).UseConfigVault();

        act.Should().Throw<InvalidOperationException>().WithMessage("Invalid ConfigVault catalog*duplicate service ids*");
    }

    [Theory]
    [InlineData("CertificatePath")]
    [InlineData("PrivateKeyPath")]
    [InlineData("KeyRingPath")]
    public void UseConfigVault_WithoutAnEncryptionPath_ShouldNameTheMissingSetting(string name)
    {
        var settings = Settings();
        settings.Remove($"ConfigVault:Encryption:{name}");

        var act = () => Builder(settings).UseConfigVault();

        act.Should().Throw<InvalidOperationException>().WithMessage($"ConfigVault:Encryption:{name} must be provisioned*");
    }

    [Fact]
    public void UseConfigVault_WithACertificateKeyShorterThan3072Bits_ShouldBeRejected()
    {
        var act = () => Builder(Settings(certificates.Weak)).UseConfigVault();

        act.Should().Throw<InvalidOperationException>().WithMessage("*at least 3072 bits*");
    }

    [Fact]
    public void UseConfigVault_WithAnExpiredCertificate_ShouldBeRejected()
    {
        var act = () => Builder(Settings(certificates.Expired)).UseConfigVault();

        act.Should().Throw<InvalidOperationException>().WithMessage("*currently valid RSA certificate*");
    }

    [Fact]
    public void UseConfigVault_WithACertificateNotValidYet_ShouldBeRejected()
    {
        var act = () => Builder(Settings(certificates.NotYetValid)).UseConfigVault();

        act.Should().Throw<InvalidOperationException>().WithMessage("*currently valid RSA certificate*");
    }

    [Fact]
    public void UseConfigVault_WithNullBuilder_ShouldThrow()
    {
        var act = () => ConfigVaultExtensions.UseConfigVault(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public async Task UseConfigVault_ShouldRegisterTheCatalogAndEncryptValuesWithTheCertificateProtectedKeyRing()
    {
        var settings = Settings();
        var builder = Builder(settings);

        var returned = builder.UseConfigVault();

        returned.Should().BeSameAs(builder);
        await using var provider = builder.Services.BuildServiceProvider();
        provider.GetRequiredService<VaultCatalog>().Secrets.Should().ContainSingle(s => s.Name == "users-database");
        var protector = provider.GetRequiredService<IVaultSecretProtector>();
        var secretId = VaultSecretId.New();
        var versionId = Guid.NewGuid();
        var cipher = protector.Protect(secretId, versionId, "test-secret-value");
        cipher.Should().NotContain("test-secret-value");
        protector.Unprotect(secretId, versionId, cipher).Should().Be("test-secret-value");
        Directory.EnumerateFiles(settings["ConfigVault:Encryption:KeyRingPath"]!, "*.xml").Should().NotBeEmpty();
    }

    [Theory]
    [InlineData(VaultPermissions.Read)]
    [InlineData(VaultPermissions.Manage)]
    [InlineData(VaultPermissions.RotateSecrets)]
    [InlineData(VaultPermissions.RevokeTokens)]
    public async Task Policies_ShouldAllowAdministratorsWithTheVaultScopeByDefault(string permission)
    {
        await using var provider = BuiltProvider();
        var authorization = provider.GetRequiredService<IAuthorizationService>();

        (await authorization.AuthorizeAsync(Principal(roles: "Admin"), permission)).Succeeded.Should().BeTrue();
        (await authorization.AuthorizeAsync(Principal(roles: "admin"), permission)).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData(VaultPermissions.Read)]
    [InlineData(VaultPermissions.Manage)]
    [InlineData(VaultPermissions.RotateSecrets)]
    [InlineData(VaultPermissions.RevokeTokens)]
    public async Task Policies_ShouldDenyAdministratorsWithoutTheScopeAndOtherGroups(string permission)
    {
        await using var provider = BuiltProvider();
        var authorization = provider.GetRequiredService<IAuthorizationService>();

        (await authorization.AuthorizeAsync(Principal(scope: null, roles: "Admin"), permission)).Succeeded.Should().BeFalse();
        (await authorization.AuthorizeAsync(Principal(roles: "Viewer"), permission)).Succeeded.Should().BeFalse();
        (await authorization.AuthorizeAsync(Principal(authenticated: false, roles: "Admin"), permission)).Succeeded.Should().BeFalse();
    }

    [Fact]
    public async Task ReaderPolicy_ShouldRequireAnAuthenticatedUser()
    {
        await using var provider = BuiltProvider();
        var authorization = provider.GetRequiredService<IAuthorizationService>();

        (await authorization.AuthorizeAsync(Principal(scope: null), VaultPermissions.ReaderPolicy)).Succeeded.Should().BeTrue();
        (await authorization.AuthorizeAsync(Principal(authenticated: false), VaultPermissions.ReaderPolicy)).Succeeded.Should().BeFalse();
    }

    [Theory]
    [InlineData("Bearer cv1.test-fake-token", VaultPermissions.ReaderScheme)]
    [InlineData("Bearer eyJ.test.jwt", OpenIddictScheme)]
    [InlineData("", OpenIddictScheme)]
    public async Task SelectorScheme_ShouldKeepReaderTokensAwayFromIdentityValidation(string authorization, string expectedScheme)
    {
        await using var provider = BuiltProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<PolicySchemeOptions>>().Get(SelectorScheme);
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = authorization;

        options.ForwardDefaultSelector!(context).Should().Be(expectedScheme);
    }

    [Fact]
    public async Task Schemes_ShouldRegisterTheSelectorAsDefaultAndTheReaderHandler()
    {
        await using var provider = BuiltProvider();
        var schemes = provider.GetRequiredService<IAuthenticationSchemeProvider>();

        (await schemes.GetDefaultAuthenticateSchemeAsync())!.Name.Should().Be(SelectorScheme);
        (await schemes.GetDefaultChallengeSchemeAsync())!.Name.Should().Be(SelectorScheme);
        (await schemes.GetSchemeAsync(VaultPermissions.ReaderScheme))!.HandlerType.Name.Should().Be("VaultReaderAuthenticationHandler");
    }

    private ServiceProvider BuiltProvider()
    {
        var builder = Builder(Settings());
        builder.UseConfigVault();
        return builder.Services.BuildServiceProvider();
    }
}
