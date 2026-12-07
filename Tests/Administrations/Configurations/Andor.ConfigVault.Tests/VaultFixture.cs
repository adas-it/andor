using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Domain.Events;

namespace Andor.ConfigVault.Tests;

internal static class VaultFixture
{
    public static readonly DateTime Now = new(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);

    public static VaultActor Admin { get; } = new(Guid.NewGuid().ToString(), "admin", VaultActor.User);

    public static VaultCatalog Catalog() => new()
    {
        Services =
        [
            new VaultServiceDefinition { Id = "users", Name = "Users" },
            new VaultServiceDefinition { Id = "identity", Name = "Identity" },
        ],
        Secrets =
        [
            new VaultSecretDefinition
            {
                Name = "users-database", Description = "Users DB", Kind = VaultSecretKinds.ConnectionString,
                Grants = [new VaultServiceGrant { Service = "users", ConfigurationKey = "Tenants:0:ConnectionString" }],
            },
            new VaultSecretDefinition
            {
                Name = "admin-web-client", Description = "Client", Kind = VaultSecretKinds.ClientSecret,
                Grants = [new VaultServiceGrant { Service = "identity", ConfigurationKey = "OpenIddictClients:AdminWeb:ClientSecret" }],
            },
        ],
    };

    public static VaultSecret Secret(string name = "users-database", params (string Service, string Key)[] assignments)
    {
        var (result, secret) = VaultSecret.Create(name,
            assignments.Length == 0 ? [("users", "Tenants:0:ConnectionString")] : assignments, Admin, Now);
        result.IsSuccess.Should().BeTrue();
        return secret!;
    }

    public static VaultCredential Credential(string service = "users", DateTime? expiresAt = null)
    {
        var (result, credential) = VaultCredential.Issue(VaultCredentialId.New(), service, new byte[32],
            expiresAt ?? Now.AddDays(30), Admin, Now);
        result.IsSuccess.Should().BeTrue();
        return credential!;
    }

    public static IEnumerable<VaultAuditEvent> Audits(Foundation.Domain.SeedWork.IAggregateRoot aggregate)
        => aggregate.Events.OfType<VaultAuditEvent>();
}

/// <summary>Protector that keeps the purpose visible, so tests can assert the secret/version binding.</summary>
internal sealed class FakeProtector : IVaultSecretProtector
{
    public string Protect(VaultSecretId secretId, Guid versionId, string value) => $"{secretId.Value:N}|{versionId:N}|{value}";

    public string Unprotect(VaultSecretId secretId, Guid versionId, string protectedValue)
    {
        var parts = protectedValue.Split('|', 3);
        if (parts[0] != secretId.Value.ToString("N") || parts[1] != versionId.ToString("N"))
            throw new InvalidOperationException("Purpose mismatch.");
        return parts[2];
    }
}

/// <summary>In-memory repository: enough behavior to exercise the application services.</summary>
internal sealed class FakeRepository : IVaultRepository
{
    public List<VaultSecret> Secrets { get; } = [];
    public List<VaultSecretVersion> Versions { get; } = [];
    public List<VaultCredential> Credentials { get; } = [];
    public List<VaultAuditEvent> DirectAudits { get; } = [];
    public Guid Revision { get; set; } = Guid.Empty;
    public int Saves { get; private set; }
    public bool SaveSucceeds { get; set; } = true;

    public Task<VaultSecret?> FindSecretAsync(string name, CancellationToken cancellationToken)
        => Task.FromResult(Secrets.Find(s => s.Name == name));

    public Task<IReadOnlyList<VaultSecret>> ListSecretsAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<VaultSecret>>(Secrets.ToList());

    public HashSet<string> SentAlerts { get; } = [];

    public Task<IReadOnlySet<string>> ListSentAlertsAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlySet<string>>(SentAlerts.ToHashSet());

    public void AddSentAlerts(IEnumerable<string> keys, DateTime sentAt) => SentAlerts.UnionWith(keys);

    public Task<VaultSecretVersion?> FindVersionAsync(Guid id, CancellationToken cancellationToken)
        => Task.FromResult(Versions.Find(v => v.Id == id));

    public Task<VaultCredential?> FindCredentialAsync(VaultCredentialId id, CancellationToken cancellationToken)
        => Task.FromResult(Credentials.Find(c => c.Id == id));

    public Task<IReadOnlyList<VaultCredential>> ListCredentialsAsync(CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<VaultCredential>>(Credentials.ToList());

    public Task<IReadOnlyList<VaultAssignment>> ListAssignmentsAsync(string service, CancellationToken cancellationToken)
        => Task.FromResult<IReadOnlyList<VaultAssignment>>(Secrets.Where(s => s.CurrentVersionId != Guid.Empty)
            .SelectMany(s => s.Assignments).Where(a => a.Service == service).ToList());

    public Task<bool> IsEmptyAsync(CancellationToken cancellationToken) => Task.FromResult(Secrets.Count == 0 && Credentials.Count == 0);

    public Task<Guid> GetRevisionAsync(CancellationToken cancellationToken) => Task.FromResult(Revision);

    public Task RenewRevisionAsync(CancellationToken cancellationToken)
    {
        Revision = Guid.NewGuid();
        return Task.CompletedTask;
    }

    public void Add(VaultSecret secret) => Secrets.Add(secret);

    public void Add(VaultSecretVersion version) => Versions.Add(version);

    public void Add(VaultCredential credential) => Credentials.Add(credential);

    public void AddAudit(VaultAuditEvent auditEvent) => DirectAudits.Add(auditEvent);

    public Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        Saves++;
        return Task.FromResult(SaveSucceeds);
    }

    public Task<T> InTransactionAsync<T>(Func<Task<T>> work, Func<T, bool> succeeded, CancellationToken cancellationToken) => work();
}

internal sealed class FixedTime(DateTime now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
}
