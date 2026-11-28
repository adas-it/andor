using Andor.ConfigVault.Domain.Events;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.ConfigVault.Domain;

/// <summary>
/// Reader token of one service (<c>cv1.&lt;id&gt;.&lt;random&gt;</c>). Only the SHA-256 hash of the random part is
/// stored. A service reads exactly the secrets assigned to its <see cref="Service"/> id.
/// </summary>
public sealed class VaultCredential : AggregateRoot<VaultCredentialId>
{
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromDays(365);

    private VaultCredential()
    {
    }

    public string Service { get; private set; } = "";

    public byte[] TokenHash { get; private set; } = [];

    public DateTime IssuedAt { get; private set; }

    public string IssuedBy { get; private set; } = "";

    public DateTime ExpiresAt { get; private set; }

    public DateTime? RevokedAt { get; private set; }

    public DateTime? LastUsedAt { get; private set; }

    /// <summary>Concurrency token: a bootstrap racing a revocation cannot win.</summary>
    public Guid Revision { get; private set; }

    public bool IsActive(DateTime now) => RevokedAt is null && ExpiresAt > now;

    public static (DomainResult Result, VaultCredential? Credential) Issue(VaultCredentialId id, string service,
        byte[] tokenHash, DateTime expiresAt, VaultActor actor, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);
        ArgumentNullException.ThrowIfNull(actor);

        if (!VaultNames.IsValidName(service))
        {
            return (DomainResult.Failure([new Notification(nameof(Service), "Invalid service id.", VaultDomainErrors.InvalidName)]), null);
        }

        if (expiresAt <= now || expiresAt > now + MaxLifetime)
        {
            return (DomainResult.Failure([new Notification(nameof(ExpiresAt),
                "The expiry must be in the future and at most one year away.", VaultDomainErrors.InvalidExpiry)]), null);
        }

        var credential = new VaultCredential
        {
            Id = id,
            Service = service,
            TokenHash = tokenHash,
            IssuedAt = now,
            IssuedBy = actor.Name,
            ExpiresAt = expiresAt,
            Revision = Guid.NewGuid(),
        };
        credential.RaiseDomainEvent(VaultAuditEvent.Create(actor, "token.issue", $"{service}/{id}", id.Value, now));
        return (DomainResult.Success(), credential);
    }

    public DomainResult Revoke(VaultActor actor, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (RevokedAt is not null)
        {
            return DomainResult.Failure([new Notification(nameof(RevokedAt), "The token is already revoked.", VaultDomainErrors.AlreadyRevoked)]);
        }

        RevokedAt = now;
        Revision = Guid.NewGuid();
        RaiseDomainEvent(VaultAuditEvent.Create(actor, "token.revoke", $"{Service}/{Id}", Id.Value, now));
        return DomainResult.Success();
    }

    /// <summary>Records a successful bootstrap read by the service itself.</summary>
    public void MarkUsed(DateTime now)
    {
        LastUsedAt = now;
        Revision = Guid.NewGuid();
        RaiseDomainEvent(VaultAuditEvent.Create(new VaultActor(Id.ToString(), Service, VaultActor.Service),
            "bootstrap.read", Service, Id.Value, now));
    }
}
