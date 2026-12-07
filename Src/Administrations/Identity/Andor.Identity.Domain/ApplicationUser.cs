namespace Andor.Identity.Domain;

public class ApplicationUser
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = default!;
    /// <summary>Null while a self-service account is waiting for its first password (see <see cref="PasswordSetupTicketHash"/>).</summary>
    public string? PasswordHash { get; set; }

    /// <summary>
    /// Lowercase hex SHA-256 of the one-time ticket issued by Onboarding when the e-mail was verified. The ticket itself
    /// never reaches this service; only its hash travels on the bus. Cleared once the first password is set.
    /// </summary>
    public string? PasswordSetupTicketHash { get; set; }

    public DateTime? PasswordSetupTicketExpiresAt { get; set; }

    /// <summary>Lowercase hex SHA-256 of the one-time link of "forgot password". Only the hash is stored.</summary>
    public string? PasswordResetTicketHash { get; set; }

    public DateTime? PasswordResetTicketExpiresAt { get; set; }

    /// <summary>
    /// The primary group, kept for the screens and APIs that show a single group. The complete set of groups is
    /// <see cref="Memberships"/>; the primary group is always one of them.
    /// </summary>
    public string Group { get; set; } = IdentityGroups.Users;

    /// <summary>Every group membership of the account. Load it (Include) before reading <see cref="GetGroupNames"/>.</summary>
    public List<UserGroup> Memberships { get; } = [];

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

    /// <summary>The primary group plus every membership, without duplicates.</summary>
    public IReadOnlyList<string> GetGroupNames()
        => Memberships.Select(membership => membership.Group).Append(Group)
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public bool MfaEnabled => MfaSecret is not null;

    public bool IsExternal => ExternalKey is not null;

    public bool IsInGroup(string group)
        => GetGroupNames().Contains(group, StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds a membership when the account is not a member yet. Returns whether one was added.</summary>
    public bool AddMembership(string group, string source, DateTime utcNow)
    {
        if (Memberships.Any(membership => string.Equals(membership.Group, group, StringComparison.OrdinalIgnoreCase)))
            return false;

        Memberships.Add(new UserGroup { UserId = Id, Group = group, Source = source, AddedAt = utcNow });
        return true;
    }

    public bool IsLockedOut(DateTime utcNow) => LockoutEnd is { } end && end > utcNow;
}
