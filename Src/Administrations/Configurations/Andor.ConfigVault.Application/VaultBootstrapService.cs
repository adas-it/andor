using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Domain.Events;
using Andor.Foundation.Contracts.Results;

namespace Andor.ConfigVault.Application;

public interface IVaultBootstrapService
{
    /// <summary>Returns the credential only when the token is well-formed, matches its hash and is active.</summary>
    Task<VaultCredential?> AuthenticateAsync(string token, CancellationToken cancellationToken);

    /// <summary>Decrypts the current value of every secret assigned to the credential's service.</summary>
    Task<ApplicationResult<VaultBootstrapResponse>> BootstrapAsync(VaultCredentialId credentialId, CancellationToken cancellationToken);
}

internal sealed class VaultBootstrapService(
    IVaultRepository repository,
    IVaultSecretProtector protector,
    IVaultTokenCodec tokens,
    VaultCatalog catalog,
    TimeProvider time) : IVaultBootstrapService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<VaultCredential?> AuthenticateAsync(string token, CancellationToken cancellationToken)
    {
        if (!tokens.TryReadId(token, out var id))
            return null;

        var credential = await repository.FindCredentialAsync(id, cancellationToken).ConfigureAwait(false);
        return credential is not null && credential.IsActive(Now) && tokens.Verify(token, id, credential.TokenHash)
            ? credential
            : null;
    }

    public async Task<ApplicationResult<VaultBootstrapResponse>> BootstrapAsync(VaultCredentialId credentialId,
        CancellationToken cancellationToken)
    {
        var credential = await repository.FindCredentialAsync(credentialId, cancellationToken).ConfigureAwait(false);
        if (credential is null || !credential.IsActive(Now))
            return await DeniedAsync(credentialId, credential?.Service ?? "unknown", cancellationToken).ConfigureAwait(false);

        // A secret removed or renamed in the catalog keeps its rows, and the portal no longer shows it: it must not
        // reach the services any more.
        var assignments = (await repository.ListAssignmentsAsync(credential.Service, cancellationToken).ConfigureAwait(false))
            .Where(a => catalog.FindSecret(a.SecretName) is not null)
            .ToList();
        if (assignments.Count == 0)
            return await DeniedAsync(credentialId, credential.Service, cancellationToken).ConfigureAwait(false);

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assignment in assignments)
        {
            var secret = await repository.FindSecretAsync(assignment.SecretName, cancellationToken).ConfigureAwait(false);
            if (secret is null || secret.CurrentVersionId == Guid.Empty)
                return VaultErrors.Fail<VaultBootstrapResponse>(VaultErrors.NotFound($"Secret '{assignment.SecretName}' has no value yet."));

            var version = await repository.FindVersionAsync(secret.CurrentVersionId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The current secret version is missing.");
            values.Add(assignment.ConfigurationKey, protector.Unprotect(secret.Id, version.Id, version.ProtectedValue));
        }

        credential.MarkUsed(Now);
        return await repository.SaveAsync(cancellationToken).ConfigureAwait(false)
            ? new VaultBootstrapResponse { Values = values }
            : VaultErrors.Fail<VaultBootstrapResponse>(VaultErrors.Conflict());
    }

    private async Task<ApplicationResult<VaultBootstrapResponse>> DeniedAsync(VaultCredentialId id, string service,
        CancellationToken cancellationToken)
    {
        repository.AddAudit(VaultAuditEvent.Create(new VaultActor(id.ToString(), service, VaultActor.Service),
            "bootstrap.read", service, id.Value, Now, VaultAuditEvent.Denied));
        await repository.SaveAsync(cancellationToken).ConfigureAwait(false);
        return VaultErrors.Fail<VaultBootstrapResponse>(VaultErrors.Forbidden());
    }
}
