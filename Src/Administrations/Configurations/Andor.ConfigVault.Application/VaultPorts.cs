using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Domain.Events;

namespace Andor.ConfigVault.Application;

/// <summary>Persistence of the vault. Implemented with EF Core on the module's PrincipalContext (Outbox).</summary>
public interface IVaultRepository
{
    Task<VaultSecret?> FindSecretAsync(string name, CancellationToken cancellationToken);

    Task<IReadOnlyList<VaultSecret>> ListSecretsAsync(CancellationToken cancellationToken);

    Task<VaultSecretVersion?> FindVersionAsync(Guid id, CancellationToken cancellationToken);

    Task<VaultCredential?> FindCredentialAsync(VaultCredentialId id, CancellationToken cancellationToken);

    Task<IReadOnlyList<VaultCredential>> ListCredentialsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<VaultAssignment>> ListAssignmentsAsync(string service, CancellationToken cancellationToken);

    Task<bool> IsEmptyAsync(CancellationToken cancellationToken);

    /// <summary>The expiry warnings already e-mailed.</summary>
    Task<IReadOnlySet<string>> ListSentAlertsAsync(CancellationToken cancellationToken);

    void AddSentAlerts(IEnumerable<string> keys, DateTime sentAt);

    /// <summary>Optimistic concurrency token of the whole management state.</summary>
    Task<Guid> GetRevisionAsync(CancellationToken cancellationToken);

    Task RenewRevisionAsync(CancellationToken cancellationToken);

    void Add(VaultSecret secret);

    void Add(VaultSecretVersion version);

    void Add(VaultCredential credential);

    /// <summary>Audit for operations with no aggregate change (denials). Written to the Outbox like domain events.</summary>
    void AddAudit(VaultAuditEvent auditEvent);

    /// <summary>Saves aggregates and their domain events (Outbox). False when a concurrent change won.</summary>
    Task<bool> SaveAsync(CancellationToken cancellationToken);

    /// <summary>Runs <paramref name="work"/> in a serializable transaction, committed only on success.</summary>
    Task<T> InTransactionAsync<T>(Func<Task<T>> work, Func<T, bool> succeeded, CancellationToken cancellationToken);
}

/// <summary>Encrypts values with a purpose bound to the secret id and version id.</summary>
public interface IVaultSecretProtector
{
    string Protect(VaultSecretId secretId, Guid versionId, string value);

    string Unprotect(VaultSecretId secretId, Guid versionId, string protectedValue);
}

public interface IVaultTokenCodec
{
    IssuedVaultToken Issue(VaultCredentialId credentialId);

    bool TryReadId(string token, out VaultCredentialId credentialId);

    bool Verify(string token, VaultCredentialId credentialId, byte[] expectedHash);
}

public sealed record IssuedVaultToken(string Token, byte[] Hash);
