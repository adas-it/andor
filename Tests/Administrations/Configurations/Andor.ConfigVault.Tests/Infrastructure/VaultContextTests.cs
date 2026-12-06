using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Domain.Events;
using Andor.ConfigVault.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Andor.ConfigVault.Tests.Infrastructure;

public class VaultContextTests
{
    private const string FakeConnectionString = "Server=test-server;Database=test-vault";

    private static VaultContext SqlServerContext()
    {
        var options = new DbContextOptionsBuilder<VaultContext>();
        VaultContext.Configure(options, FakeConnectionString);
        return new VaultContext(options.Options);
    }

    [Fact]
    public void Model_ShouldMapEveryVaultEntityIntoTheVaultSchema()
    {
        using var context = SqlServerContext();

        var tables = new[] { typeof(VaultSecret), typeof(VaultSecretVersion), typeof(VaultCredential), typeof(VaultState), typeof(VaultAssignment) }
            .Select(type => context.Model.FindEntityType(type)!)
            .ToList();

        tables.Should().OnlyContain(entity => entity.GetSchema() == VaultContext.Schema);
        tables.Select(entity => entity.GetTableName()).Should()
            .BeEquivalentTo("Secrets", "SecretVersions", "Credentials", "State", "Assignments");
    }

    [Fact]
    public void Model_ShouldKeepSecretNamesAndServiceKeysUnique()
    {
        using var context = SqlServerContext();

        var secret = context.Model.FindEntityType(typeof(VaultSecret))!;
        secret.GetIndexes().Should().ContainSingle(i => i.IsUnique && i.Properties.Single().Name == nameof(VaultSecret.Name));
        var assignment = context.Model.FindEntityType(typeof(VaultAssignment))!;
        assignment.GetIndexes().Should().ContainSingle(i => i.IsUnique
            && i.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(VaultAssignment.Service), nameof(VaultAssignment.ConfigurationKey) }));
    }

    [Fact]
    public void Model_ShouldUseTheSecretVersionAndCredentialRevisionAsConcurrencyTokens()
    {
        using var context = SqlServerContext();

        context.Model.FindEntityType(typeof(VaultSecret))!.FindProperty(nameof(VaultSecret.CurrentVersionId))!.IsConcurrencyToken.Should().BeTrue();
        context.Model.FindEntityType(typeof(VaultCredential))!.FindProperty(nameof(VaultCredential.Revision))!.IsConcurrencyToken.Should().BeTrue();
        context.Model.FindEntityType(typeof(VaultState))!.FindProperty(nameof(VaultState.Revision))!.IsConcurrencyToken.Should().BeTrue();
    }

    [Fact]
    public void Configure_ShouldTargetSqlServerWithTheGivenConnectionString()
    {
        using var context = SqlServerContext();

        context.Database.ProviderName.Should().Be("Microsoft.EntityFrameworkCore.SqlServer");
        context.Database.GetConnectionString().Should().Contain("test-server").And.Contain("test-vault");
    }

    [Fact]
    public void Configure_WithoutOptions_ShouldThrow()
    {
        var act = () => VaultContext.Configure(null!, FakeConnectionString);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void EnqueueAudit_WithoutAnEvent_ShouldThrow()
    {
        using var context = SqlServerContext();

        var act = () => context.EnqueueAudit(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void EnqueueAudit_ShouldTrackAnOutboxMessageWithTheSerializedAudit()
    {
        using var context = SqlServerContext();
        var audit = VaultAuditEvent.Create(VaultFixture.Admin, "token.revoke", "users/1", Guid.NewGuid(), VaultFixture.Now);

        context.EnqueueAudit(audit);

        var message = context.OutboxMessages.Local.Should().ContainSingle().Subject;
        message.Type.Should().Be(typeof(VaultAuditEvent).AssemblyQualifiedName);
        message.Content.Should().Contain("token.revoke");
    }

    [Fact]
    public void DesignTimeFactory_ShouldCreateASqlServerContextWithoutConnecting()
    {
        var factoryType = typeof(VaultContext).Assembly.GetType("Andor.ConfigVault.Infrastructure.VaultContextDesignTimeFactory")!;
        var factory = (IDesignTimeDbContextFactory<VaultContext>)Activator.CreateInstance(factoryType, nonPublic: true)!;

        using var context = factory.CreateDbContext([]);

        context.Database.ProviderName.Should().Be("Microsoft.EntityFrameworkCore.SqlServer");
    }
}
