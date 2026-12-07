using System.Data;
using Andor.ConfigVault.Application;
using Andor.ConfigVault.Domain;
using Andor.ConfigVault.Domain.Events;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Andor.ConfigVault.Infrastructure;

internal sealed partial class VaultRepository(VaultContext context, ILogger<VaultRepository> logger) : IVaultRepository
{
    private VaultState? _state;

    public Task<VaultSecret?> FindSecretAsync(string name, CancellationToken cancellationToken)
        => context.Secrets.SingleOrDefaultAsync(s => s.Name == name, cancellationToken);

    public async Task<IReadOnlyList<VaultSecret>> ListSecretsAsync(CancellationToken cancellationToken)
        => await context.Secrets.OrderBy(s => s.Name).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<VaultSecretVersion?> FindVersionAsync(Guid id, CancellationToken cancellationToken)
        => context.Versions.AsNoTracking().SingleOrDefaultAsync(v => v.Id == id, cancellationToken);

    public Task<VaultCredential?> FindCredentialAsync(VaultCredentialId id, CancellationToken cancellationToken)
        => context.Credentials.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    public async Task<IReadOnlyList<VaultCredential>> ListCredentialsAsync(CancellationToken cancellationToken)
        => await context.Credentials.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<VaultAssignment>> ListAssignmentsAsync(string service, CancellationToken cancellationToken)
        => (await context.Secrets.AsNoTracking()
                .Where(s => s.CurrentVersionId != Guid.Empty && s.Assignments.Any(a => a.Service == service))
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .SelectMany(s => s.Assignments.Where(a => a.Service == service))
            .ToList();

    public async Task<bool> IsEmptyAsync(CancellationToken cancellationToken)
        => !await context.Secrets.AnyAsync(cancellationToken).ConfigureAwait(false)
           && !await context.Credentials.AnyAsync(cancellationToken).ConfigureAwait(false);

    public async Task<Guid> GetRevisionAsync(CancellationToken cancellationToken)
        => (await LoadStateAsync(cancellationToken).ConfigureAwait(false)).Revision;

    public async Task RenewRevisionAsync(CancellationToken cancellationToken)
        => (await LoadStateAsync(cancellationToken).ConfigureAwait(false)).Revision = Guid.NewGuid();

    public void Add(VaultSecret secret) => context.Secrets.Add(secret);

    public void Add(VaultSecretVersion version) => context.Versions.Add(version);

    public void Add(VaultCredential credential) => context.Credentials.Add(credential);

    public void AddAudit(VaultAuditEvent auditEvent) => context.EnqueueAudit(auditEvent);

    public async Task<IReadOnlySet<string>> ListSentAlertsAsync(CancellationToken cancellationToken)
        => (await context.SentAlerts.AsNoTracking().Select(a => a.Key).ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);

    public void AddSentAlerts(IEnumerable<string> keys, DateTime sentAt)
        => context.SentAlerts.AddRange(keys.Select(key => new VaultSentAlert { Key = key, SentAt = sentAt }));

    public async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            // PrincipalContext copies the aggregates' domain events (audit) into the Outbox in this same save.
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            WriteConflict(logger);
            return false;
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            WriteConflict(logger);
            return false;
        }
    }

    public async Task<T> InTransactionAsync<T>(Func<Task<T>> work, Func<T, bool> succeeded, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(succeeded);

        await using var transaction = await context.Database
            .BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken).ConfigureAwait(false);
        var result = await work().ConfigureAwait(false);
        if (succeeded(result))
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<VaultState> LoadStateAsync(CancellationToken cancellationToken)
        => _state ??= await context.State.SingleAsync(s => s.Id == VaultState.SingletonId, cancellationToken).ConfigureAwait(false);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ConfigVault write rejected because persisted state changed.")]
    private static partial void WriteConflict(ILogger logger);
}
