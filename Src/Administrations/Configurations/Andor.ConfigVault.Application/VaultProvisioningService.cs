using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;

namespace Andor.ConfigVault.Application;

public interface IVaultProvisioningService
{
    /// <summary>
    /// First installation: encrypts one value for every catalog secret, applies the catalog's default assignments and
    /// issues one 90-day token per service that receives at least one secret. Requires an unused vault.
    /// </summary>
    Task<IReadOnlyList<VaultCredentialIssuedResponse>> ProvisionAsync(IReadOnlyDictionary<string, string> values,
        CancellationToken cancellationToken);
}

internal sealed class VaultProvisioningService(
    IVaultRepository repository,
    VaultCatalog catalog,
    IVaultSecretProtector protector,
    IVaultTokenCodec tokens,
    TimeProvider time) : IVaultProvisioningService
{
    public static readonly TimeSpan InitialTokenLifetime = TimeSpan.FromDays(90);

    public async Task<IReadOnlyList<VaultCredentialIssuedResponse>> ProvisionAsync(IReadOnlyDictionary<string, string> values,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);

        // A certificate the vault can generate may be left out of the file.
        var missing = catalog.Secrets.Where(s => s.CertificateUsage is null && !values.ContainsKey(s.Name))
            .Select(s => s.Name).ToArray();
        var unknown = values.Keys.Where(k => catalog.FindSecret(k) is null).ToArray();
        var invalid = catalog.Secrets.Where(s => values.ContainsKey(s.Name) && !VaultCatalog.IsValidValue(s.Kind, values[s.Name]))
            .Select(s => $"{s.Name} ({s.Kind})").ToArray();
        if (missing.Length > 0 || unknown.Length > 0 || invalid.Length > 0)
            throw new InvalidOperationException("The provisioning file must contain exactly one valid value per catalog secret. "
                + $"Missing: [{string.Join(", ", missing)}] Unknown: [{string.Join(", ", unknown)}] Invalid: [{string.Join(", ", invalid)}]. "
                + "Values are never printed.");

        return await repository.InTransactionAsync(async () =>
        {
            if (!await repository.IsEmptyAsync(cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("Provisioning requires an unused vault. Use the administration portal for later changes.");

            var now = time.GetUtcNow().UtcDateTime;
            var actor = VaultActor.LocalInstaller;
            foreach (var definition in catalog.Secrets)
            {
                var (created, secret) = VaultSecret.Create(definition.Name,
                    definition.Grants.Select(g => (g.Service, g.ConfigurationKey)).ToArray(), actor, now);
                if (created.IsFailure)
                    throw new InvalidOperationException($"Secret '{definition.Name}' could not be created.");
                repository.Add(secret!);
                var versionId = VaultSecretVersion.NewId();
                var value = values.TryGetValue(definition.Name, out var provided)
                    ? provided
                    : VaultCertificates.Create(definition.Name, definition.CertificateUsage!, time.GetUtcNow());
                var expiresAt = definition.Kind == VaultSecretKinds.Certificate ? VaultCertificates.ExpiryOf(value) : null;
                repository.Add(secret!.SetValue(versionId, protector.Protect(secret.Id, versionId, value), actor, now, expiresAt));
            }

            var issued = new List<VaultCredentialIssuedResponse>();
            foreach (var serviceId in catalog.Services.Where(s => catalog.Secrets.Any(d => d.Grants.Any(g => g.Service == s.Id))).Select(s => s.Id))
            {
                var id = VaultCredentialId.New();
                var token = tokens.Issue(id);
                var (result, credential) = VaultCredential.Issue(id, serviceId, token.Hash, now + InitialTokenLifetime, actor, now);
                if (result.IsFailure)
                    throw new InvalidOperationException($"The token of '{serviceId}' could not be issued.");
                repository.Add(credential!);
                issued.Add(new VaultCredentialIssuedResponse(id.Value, serviceId, token.Token, credential!.ExpiresAt));
            }

            await repository.RenewRevisionAsync(cancellationToken).ConfigureAwait(false);
            if (!await repository.SaveAsync(cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("The vault changed during provisioning; nothing was committed.");
            return (IReadOnlyList<VaultCredentialIssuedResponse>)issued;
        }, _ => true, cancellationToken).ConfigureAwait(false);
    }
}
