namespace Andor.Identity.Domain;

public class ApplicationUser
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = default!;
    public string PasswordHash { get; set; } = default!;

    /// <summary>
    /// The authorization group this user belongs to (e.g. "Administrador", "Administrador Senior").
    /// Issued into the access token so resource APIs can resolve fine-grained permissions per group
    /// without querying this Identity API on every request.
    /// </summary>
    public string Group { get; set; } = "User";

    public string? FullName { get; set; }
    public string? Email { get; set; }
    public string? Description { get; set; }

    public bool Enabled { get; set; } = true;
    public bool MustChangePassword { get; set; }

    public int AccessFailedCount { get; set; }
    public DateTime? LockoutEnd { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? PasswordChangedAt { get; set; }
    public DateTime? LastSignInAt { get; set; }

    /// <summary>Rotated whenever credentials or account state change, ending every existing browser session.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>JSON array with the most recent previous password hashes, newest first.</summary>
    public string? PasswordHistoryJson { get; set; }

    /// <summary>Data-protected Base32 TOTP secret of a completed enrollment.</summary>
    public string? MfaSecret { get; set; }

    /// <summary>Data-protected Base32 TOTP secret shown during enrollment but not confirmed yet.</summary>
    public string? MfaPendingSecret { get; set; }

    public long? MfaLastAcceptedStep { get; set; }

    /// <summary>JSON array with SHA-256 hashes of the unused recovery codes.</summary>
    public string? MfaRecoveryCodesJson { get; set; }

    public DateTime? MfaEnabledAt { get; set; }

    /// <summary>Configured key of the external identity provider that owns this account; null for local accounts.</summary>
    public string? ExternalProvider { get; set; }

    /// <summary>SHA-256 of provider, issuer and subject: the stable identity of an external account.</summary>
    public string? ExternalKey { get; set; }

    public bool MfaEnabled => MfaSecret is not null;

    public bool IsExternal => ExternalKey is not null;

    public bool IsLockedOut(DateTime utcNow) => LockoutEnd is { } end && end > utcNow;
}
