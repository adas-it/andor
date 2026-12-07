using System.Security.Cryptography.X509Certificates;

namespace Andor.ConfigVault.Application;

/// <summary>Sends the e-mail listing what is about to expire.</summary>
public interface IVaultExpiryNotifier
{
    Task SendAsync(string connectionString, string email, string items, CancellationToken cancellationToken);
}

/// <summary>
/// Warns, 30 days and 7 days before and again when it happens, that a secret value, a service token or the vault's own
/// encryption certificate is expiring. The address is the <c>expiry-alert-email</c> secret; the e-mail goes through the
/// notification queue the vault already holds a connection string for.
/// </summary>
public sealed class VaultExpiryAlertService(
    IVaultRepository repository,
    IVaultSecretProtector protector,
    IVaultExpiryNotifier notifier,
    X509Certificate2 encryptionCertificate,
    TimeProvider time)
{
    public const string EmailSecret = "expiry-alert-email";
    public const string QueueSecret = "accounts-request-notification-send";

    private sealed record Expiring(string Key, string Line);

    /// <summary>Returns how many items were reported.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var email = await ReadAsync(EmailSecret, cancellationToken).ConfigureAwait(false);
        var connectionString = await ReadAsync(QueueSecret, cancellationToken).ConfigureAwait(false);
        if (email is null || connectionString is null)
            return 0;

        var now = time.GetUtcNow().UtcDateTime;
        var items = new List<Expiring>();

        void Consider(string what, DateTime expiresAt)
        {
            var days = (expiresAt - now).TotalDays;
            int? step = days switch
            {
                < -30 => null,
                <= 0 => 0,
                <= 7 => 7,
                <= 30 => 30,
                _ => null,
            };
            if (step is null)
                return;

            var when = step == 0 ? "expired on" : "expires on";
            items.Add(new Expiring($"{what}|{expiresAt:yyyyMMddHHmm}|{step}", $"{what} {when} {expiresAt:yyyy-MM-dd}"));
        }

        foreach (var secret in await repository.ListSecretsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (secret.ExpiresAt is { } expiresAt)
                Consider($"Secret {secret.Name}", expiresAt);
        }

        // Only the newest token of each service matters: an older one was already replaced.
        var credentials = await repository.ListCredentialsAsync(cancellationToken).ConfigureAwait(false);
        foreach (var service in credentials.Where(c => c.RevokedAt is null).GroupBy(c => c.Service))
            Consider($"Token of service {service.Key}", service.Max(c => c.ExpiresAt));

        Consider("Vault encryption certificate", encryptionCertificate.NotAfter.ToUniversalTime());

        var sent = await repository.ListSentAlertsAsync(cancellationToken).ConfigureAwait(false);
        var pending = items.Where(i => !sent.Contains(i.Key)).ToList();
        if (pending.Count == 0)
            return 0;

        await notifier.SendAsync(connectionString, email, string.Join('\n', pending.Select(i => i.Line)), cancellationToken)
            .ConfigureAwait(false);
        repository.AddSentAlerts(pending.Select(i => i.Key), now);
        await repository.SaveAsync(cancellationToken).ConfigureAwait(false);
        return pending.Count;
    }

    private async Task<string?> ReadAsync(string name, CancellationToken cancellationToken)
    {
        var secret = await repository.FindSecretAsync(name, cancellationToken).ConfigureAwait(false);
        if (secret is null)
            return null;

        var version = await repository.FindVersionAsync(secret.CurrentVersionId, cancellationToken).ConfigureAwait(false);
        return version is null ? null : protector.Unprotect(secret.Id, version.Id, version.ProtectedValue).Trim();
    }
}
