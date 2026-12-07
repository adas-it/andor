using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Andor.Foundation.Contracts.Results;

namespace Andor.ConfigVault.Application;

public interface IVaultManagementService
{
    Task<ApplicationResult<VaultManagementView>> ReadAsync(CancellationToken cancellationToken);

    Task<ApplicationResult<VaultManagementView>> SetValueAsync(string name, SetVaultSecretValueRequest request,
        VaultActor actor, CancellationToken cancellationToken);

    Task<ApplicationResult<VaultManagementView>> SetAccessAsync(string name, SetVaultSecretAccessRequest request,
        VaultActor actor, CancellationToken cancellationToken);

    Task<ApplicationResult<VaultCredentialIssuedResponse>> IssueTokenAsync(string service, IssueServiceTokenRequest request,
        VaultActor actor, CancellationToken cancellationToken);

    Task<ApplicationResult<VaultManagementView>> RevokeTokenAsync(Guid credentialId, VaultActor actor,
        CancellationToken cancellationToken);
}

/// <summary>
/// Administration use cases. Changes apply immediately (there is no Draft/Activation step in Andor); services pick up
/// new values on their next start. Every write checks the management revision and is audited through the Outbox.
/// </summary>
internal sealed class VaultManagementService(
    IVaultRepository repository,
    VaultCatalog catalog,
    IVaultSecretProtector protector,
    IVaultTokenCodec tokens,
    TimeProvider time) : IVaultManagementService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<ApplicationResult<VaultManagementView>> ReadAsync(CancellationToken cancellationToken)
    {
        var revision = await repository.GetRevisionAsync(cancellationToken).ConfigureAwait(false);
        var secrets = (await repository.ListSecretsAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(s => s.Name, StringComparer.Ordinal);
        var credentials = await repository.ListCredentialsAsync(cancellationToken).ConfigureAwait(false);

        var managed = catalog.Secrets.Select(definition =>
        {
            secrets.TryGetValue(definition.Name, out var secret);
            var grants = secret is null
                ? definition.Grants
                : secret.Assignments.OrderBy(a => a.Service, StringComparer.Ordinal)
                    .Select(a => new VaultServiceGrant { Service = a.Service, ConfigurationKey = a.ConfigurationKey }).ToList();
            var hasValue = secret is not null && secret.CurrentVersionId != Guid.Empty;
            return new VaultManagedSecret(definition.Name, definition.Description, definition.Kind,
                hasValue ? secret!.CurrentVersionId : null, secret?.UpdatedAt, secret?.UpdatedBy,
                secret?.ExpiresAt, grants);
        }).ToArray();

        return new VaultManagementView(revision, catalog.Services, managed,
            credentials.OrderBy(c => c.Service, StringComparer.Ordinal).ThenByDescending(c => c.IssuedAt)
                .Select(c => new VaultCredentialResponse(c.Id.Value, c.Service, c.IssuedAt, c.IssuedBy, c.ExpiresAt,
                    c.RevokedAt, c.LastUsedAt)).ToArray());
    }

    public Task<ApplicationResult<VaultManagementView>> SetValueAsync(string name, SetVaultSecretValueRequest request,
        VaultActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return WriteAsync(request.Revision, async () =>
        {
            var definition = catalog.FindSecret(name);
            if (definition is null)
                return VaultErrors.Fail<VaultManagementView>(VaultErrors.NotFound("The installer has not declared this secret."));
            if (!VaultCatalog.IsValidValue(definition.Kind, request.Value))
                return VaultErrors.Fail<VaultManagementView>(VaultErrors.Invalid(InvalidValueMessage(definition.Kind)));

            var secret = await repository.FindSecretAsync(name, cancellationToken).ConfigureAwait(false);
            if (secret is null)
            {
                var (created, newSecret) = VaultSecret.Create(name,
                    definition.Grants.Select(g => (g.Service, g.ConfigurationKey)).ToArray(), actor, Now);
                if (created.IsFailure)
                    return VaultErrors.FromDomain<VaultManagementView>(created);
                secret = newSecret!;
                repository.Add(secret);
            }

            var versionId = Domain.VaultSecretVersion.NewId();
            var expiresAt = definition.Kind == VaultSecretKinds.Certificate ? VaultCertificates.ExpiryOf(request.Value) : null;
            repository.Add(secret.SetValue(versionId, protector.Protect(secret.Id, versionId, request.Value), actor, Now, expiresAt));
            return ApplicationResult<VaultManagementView>.Success();
        }, cancellationToken);
    }

    public Task<ApplicationResult<VaultManagementView>> SetAccessAsync(string name, SetVaultSecretAccessRequest request,
        VaultActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return WriteAsync(request.Revision, async () =>
        {
            if (catalog.FindSecret(name) is null)
                return VaultErrors.Fail<VaultManagementView>(VaultErrors.NotFound("The installer has not declared this secret."));
            if (request.Grants.Count > VaultNames.MaxAssignmentsPerService || request.Grants.Any(g => !catalog.HasService(g.Service)))
                return VaultErrors.Fail<VaultManagementView>(VaultErrors.Invalid("Assign only installed services."));

            var secret = await repository.FindSecretAsync(name, cancellationToken).ConfigureAwait(false);
            if (secret is null)
                return VaultErrors.Fail<VaultManagementView>(VaultErrors.Invalid("Set a value before changing who receives the secret."));

            var others = (await repository.ListSecretsAsync(cancellationToken).ConfigureAwait(false))
                .Where(s => s.Name != name).SelectMany(s => s.Assignments).ToArray();
            if (request.Grants.Any(g => others.Any(o => o.Service == g.Service
                    && string.Equals(o.ConfigurationKey, g.ConfigurationKey, StringComparison.OrdinalIgnoreCase))))
                return VaultErrors.Fail<VaultManagementView>(VaultErrors.Invalid("A service already receives another secret under that configuration key."));

            var changed = secret.SetAssignments(request.Grants.Select(g => (g.Service, g.ConfigurationKey)).ToArray(), actor, Now);
            return changed.IsSuccess
                ? ApplicationResult<VaultManagementView>.Success()
                : VaultErrors.FromDomain<VaultManagementView>(changed);
        }, cancellationToken);
    }

    public async Task<ApplicationResult<VaultCredentialIssuedResponse>> IssueTokenAsync(string service,
        IssueServiceTokenRequest request, VaultActor actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!catalog.HasService(service))
            return VaultErrors.Fail<VaultCredentialIssuedResponse>(VaultErrors.NotFound("The installer has not declared this service."));

        var assignments = await repository.ListAssignmentsAsync(service, cancellationToken).ConfigureAwait(false);
        if (assignments.Count == 0)
            return VaultErrors.Fail<VaultCredentialIssuedResponse>(VaultErrors.Invalid("Assign at least one secret with a value to this service first."));

        var id = VaultCredentialId.New();
        var token = tokens.Issue(id);
        var (issued, credential) = VaultCredential.Issue(id, service, token.Hash, request.ExpiresAt.UtcDateTime, actor, Now);
        if (issued.IsFailure)
            return VaultErrors.FromDomain<VaultCredentialIssuedResponse>(issued);

        repository.Add(credential!);
        await repository.RenewRevisionAsync(cancellationToken).ConfigureAwait(false);
        if (!await repository.SaveAsync(cancellationToken).ConfigureAwait(false))
            return VaultErrors.Fail<VaultCredentialIssuedResponse>(VaultErrors.Conflict());

        return new VaultCredentialIssuedResponse(id.Value, service, token.Token, credential!.ExpiresAt);
    }

    public async Task<ApplicationResult<VaultManagementView>> RevokeTokenAsync(Guid credentialId, VaultActor actor,
        CancellationToken cancellationToken)
    {
        var credential = await repository.FindCredentialAsync(VaultCredentialId.Load(credentialId), cancellationToken).ConfigureAwait(false);
        if (credential is null)
            return VaultErrors.Fail<VaultManagementView>(VaultErrors.NotFound("The token does not exist."));

        var revoked = credential.Revoke(actor, Now);
        if (revoked.IsFailure)
            return VaultErrors.FromDomain<VaultManagementView>(revoked);

        await repository.RenewRevisionAsync(cancellationToken).ConfigureAwait(false);
        return await repository.SaveAsync(cancellationToken).ConfigureAwait(false)
            ? await ReadAsync(cancellationToken).ConfigureAwait(false)
            : VaultErrors.Fail<VaultManagementView>(VaultErrors.Conflict());
    }

    private async Task<ApplicationResult<VaultManagementView>> WriteAsync(Guid expectedRevision,
        Func<Task<ApplicationResult<VaultManagementView>>> change, CancellationToken cancellationToken)
    {
        var result = await repository.InTransactionAsync(async () =>
        {
            if (await repository.GetRevisionAsync(cancellationToken).ConfigureAwait(false) != expectedRevision)
                return VaultErrors.Fail<VaultManagementView>(VaultErrors.Conflict());

            var changed = await change().ConfigureAwait(false);
            if (changed.IsFailure)
                return changed;

            await repository.RenewRevisionAsync(cancellationToken).ConfigureAwait(false);
            return await repository.SaveAsync(cancellationToken).ConfigureAwait(false)
                ? changed
                : VaultErrors.Fail<VaultManagementView>(VaultErrors.Conflict());
        }, r => r.IsSuccess, cancellationToken).ConfigureAwait(false);

        return result.IsSuccess ? await ReadAsync(cancellationToken).ConfigureAwait(false) : result;
    }

    private static string InvalidValueMessage(string kind) => kind switch
    {
        VaultSecretKinds.ClientSecret => "A client secret needs at least 32 characters and no placeholder.",
        VaultSecretKinds.ConnectionString => "Provide a SQL Server connection string with a server.",
        VaultSecretKinds.ServiceBus => "Provide an Azure Service Bus connection string (Endpoint=sb://...;SharedAccessKey...).",
        VaultSecretKinds.Certificate => "Provide a certificate that has not expired: base64 of a PKCS#12 file without password, with its private key.",
        _ => "Provide 1 to 16384 characters.",
    };
}
