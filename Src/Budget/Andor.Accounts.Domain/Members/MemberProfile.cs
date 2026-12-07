namespace Andor.Accounts.Domain.Members;

/// <summary>
/// Local copy of a user's display name (the Users module owns it). Fed by <c>UserCreatedDomainEvent</c>; used for
/// card holders, "lançado por", the movement history. A user without a profile shows as "Membro".
/// </summary>
public class MemberProfile
{
    public const string Unknown = "Membro";

    public Guid UserId { get; private set; }
    public string Name { get; private set; } = Unknown;
    public string Initials { get; private set; } = "M";

    /// <summary>The login e-mail (lower case), from the member's own token; null until they use the app.</summary>
    public string? Email { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    protected MemberProfile()
    {
    }

    public static MemberProfile From(Guid userId, string? firstName, string? lastName)
    {
        var profile = new MemberProfile { UserId = userId };
        profile.Rename(firstName, lastName);
        return profile;
    }

    public void Rename(string? firstName, string? lastName)
    {
        var name = $"{firstName} {lastName}".Trim();
        Name = name.Length == 0 ? Unknown : name[..Math.Min(name.Length, 120)];
        Initials = InitialsOf(Name);
        UpdatedAt = DateTime.UtcNow;
    }

    public void SetEmail(string email)
    {
        var value = email.Trim().ToLowerInvariant();
        Email = value[..Math.Min(value.Length, 254)];
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>"Marina Oliveira" → "MO"; "Téo" → "T".</summary>
    public static string InitialsOf(string? name)
    {
        var parts = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "M",
            1 => parts[0][..1].ToUpperInvariant(),
            _ => string.Concat(parts[0][..1], parts[^1][..1]).ToUpperInvariant(),
        };
    }
}

public interface IMemberProfileRepository
{
    Task<IReadOnlyDictionary<Guid, MemberProfile>> GetManyAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>Creates or renames the profile.</summary>
    Task UpsertAsync(Guid userId, string? firstName, string? lastName, CancellationToken cancellationToken);

    /// <summary>Keeps the member's login e-mail, creating the profile when there is none.</summary>
    Task SetEmailAsync(Guid userId, string email, CancellationToken cancellationToken);

    /// <summary>Whether a member of the account signs in with this e-mail.</summary>
    Task<bool> IsMemberEmailAsync(Guid accountId, string email, CancellationToken cancellationToken);
}
