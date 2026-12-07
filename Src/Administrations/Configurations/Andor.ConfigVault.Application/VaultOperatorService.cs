using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;

namespace Andor.ConfigVault.Application;

/// <summary>
/// Operator commands for a vault that is already provisioned, run on the vault host (like <c>--vault-provision</c>).
/// They go through the same use cases as the portal, as <see cref="VaultActor.LocalInstaller"/>, so they are validated
/// and audited the same way. Values never leave the process.
/// </summary>
public interface IVaultOperatorService
{
    /// <summary>Sets a catalog secret to <paramref name="value"/>.</summary>
    Task SetSecretAsync(string name, string value, CancellationToken cancellationToken);

    /// <summary>Sets <paramref name="target"/> to the current value of <paramref name="source"/> (e.g. a shared database).</summary>
    Task CopySecretAsync(string source, string target, CancellationToken cancellationToken);

    /// <summary>
    /// Creates the certificates the catalog lets the vault generate and that have no value yet. Does nothing on an unused
    /// vault, which still has to be provisioned.
    /// </summary>
    Task GenerateMissingCertificatesAsync(CancellationToken cancellationToken);

    /// <summary>Issues a reader token for <paramref name="service"/>; it is returned once and only stored as a hash.</summary>
    Task<VaultCredentialIssuedResponse> IssueTokenAsync(string service, TimeSpan lifetime, CancellationToken cancellationToken);
}

internal sealed class VaultOperatorService(
    IVaultManagementService management,
    IVaultRepository repository,
    IVaultSecretProtector protector,
    VaultCatalog catalog,
    TimeProvider time) : IVaultOperatorService
{
    public async Task GenerateMissingCertificatesAsync(CancellationToken cancellationToken)
    {
        if (await repository.IsEmptyAsync(cancellationToken).ConfigureAwait(false))
            return;

        foreach (var definition in catalog.Secrets.Where(s => s.CertificateUsage is not null))
        {
            var secret = await repository.FindSecretAsync(definition.Name, cancellationToken).ConfigureAwait(false);
            if (secret is null || secret.CurrentVersionId == Guid.Empty)
                await SetSecretAsync(definition.Name,
                    VaultCertificates.Create(definition.Name, definition.CertificateUsage!, time.GetUtcNow()), cancellationToken);
        }
    }

    public async Task SetSecretAsync(string name, string value, CancellationToken cancellationToken)
    {
        var view = Ok(await management.ReadAsync(cancellationToken));
        Ok(await management.SetValueAsync(name,
            new SetVaultSecretValueRequest { Revision = view.Revision, Value = value },
            VaultActor.LocalInstaller, cancellationToken));
    }

    public async Task CopySecretAsync(string source, string target, CancellationToken cancellationToken)
    {
        var secret = await repository.FindSecretAsync(source, cancellationToken).ConfigureAwait(false)
                     ?? throw new InvalidOperationException($"Secret '{source}' does not exist.");
        var version = await repository.FindVersionAsync(secret.CurrentVersionId, cancellationToken).ConfigureAwait(false)
                      ?? throw new InvalidOperationException($"Secret '{source}' has no value.");

        await SetSecretAsync(target, protector.Unprotect(secret.Id, version.Id, version.ProtectedValue), cancellationToken);
    }

    public async Task<VaultCredentialIssuedResponse> IssueTokenAsync(string service, TimeSpan lifetime,
        CancellationToken cancellationToken)
        => Ok(await management.IssueTokenAsync(service,
            new IssueServiceTokenRequest { ExpiresAt = time.GetUtcNow() + lifetime },
            VaultActor.LocalInstaller, cancellationToken));

    private static T Ok<T>(Foundation.Contracts.Results.ApplicationResult<T> result) where T : class
        => result.IsSuccess && result.Data is not null
            ? result.Data
            : throw new InvalidOperationException(string.Join("; ",
                result.Errors.Select(e => string.IsNullOrEmpty(e.InnerMessage) ? e.Message : $"{e.Message} {e.InnerMessage}")));
}
