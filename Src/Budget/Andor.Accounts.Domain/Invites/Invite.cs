using System.Security.Cryptography;
using System.Text;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Invites.Errors;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Invites;

/// <summary>What the inviter sees for an invite (<see cref="Invite.StatusAt"/>).</summary>
public static class InviteStatuses
{
    public const string Pending = "pending";
    public const string Expired = "expired";
    public const string Accepted = "accepted";

    /// <summary>Declined by the invitee or cancelled by a member.</summary>
    public const string Inactive = "inactive";
}

public class Invite : Entity<InviteId>
{
    /// <summary>How long an invite (and its link) stays valid after it is sent or resent.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>Length of the SHA-256 hex of the token, as stored in <see cref="TokenHash"/>.</summary>
    public const int TokenHashLength = 64;

    private const int TokenBytes = 32;

    public AccountId AccountId { get; private set; }
    public UserId? UserId { get; private set; }
    public Email? Email { get; private set; }
    public PermissionType Permission { get; private set; }
    public bool IsActive { get; private set; }
    public bool IsAccepted { get; private set; }

    /// <summary>When the invite was created (UTC).</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>When the invite stops being valid (UTC): <see cref="Lifetime"/> after it was sent or last resent.</summary>
    public DateTime ExpiresAt { get; private set; }

    /// <summary>
    /// Lowercase hex SHA-256 of the secret token in the e-mail link. The token itself is never stored. Null for invites
    /// created before tokens existed: they are answered by the signed-in flow until someone resends them.
    /// </summary>
    public string? TokenHash { get; private set; }

    protected Invite()
    {
        Permission = PermissionType.Viewer;
        IsActive = true;
        IsAccepted = false;
    }

    private Invite(InviteId id, AccountId accountId, UserId? userId, Email? email, PermissionType permission, DateTime utcNow)
    {
        Id = id;
        AccountId = accountId;
        UserId = userId;
        Email = email;
        Permission = permission;
        IsActive = true;
        IsAccepted = false;
        CreatedAt = utcNow;
        ExpiresAt = utcNow.Add(Lifetime);
    }

    public static (DomainResult, Invite?) NewForUser(
        InviteId id,
        AccountId accountId,
        UserId userId,
        PermissionType permission,
        DateTime? utcNow = null)
    {
        var entity = new Invite(id, accountId, userId, null, permission, utcNow ?? DateTime.UtcNow);
        var result = entity.Validate();

        return result.IsFailure
            ? (result, null)
            : (result, entity);
    }

    public static (DomainResult, Invite?) NewForUser(
        AccountId accountId,
        UserId userId,
        PermissionType permission,
        DateTime? utcNow = null)
        => NewForUser(InviteId.New(), accountId, userId, permission, utcNow);

    public static (DomainResult, Invite?) NewForEmail(
        InviteId id,
        AccountId accountId,
        Email email,
        PermissionType permission,
        DateTime? utcNow = null)
    {
        var entity = new Invite(id, accountId, null, email, permission, utcNow ?? DateTime.UtcNow);
        var result = entity.Validate();

        return result.IsFailure
            ? (result, null)
            : (result, entity);
    }

    public static (DomainResult, Invite?) NewForEmail(
        AccountId accountId,
        Email email,
        PermissionType permission,
        DateTime? utcNow = null)
        => NewForEmail(InviteId.New(), accountId, email, permission, utcNow);

    /// <summary>The invite can no longer be accepted: its <see cref="ExpiresAt"/> has passed.</summary>
    public bool IsExpired(DateTime utcNow) => utcNow >= ExpiresAt;

    /// <summary>Waiting for an answer: active, not accepted and not expired. Only these take a seat of the plan.</summary>
    public bool IsPending(DateTime utcNow) => IsActive && !IsAccepted && !IsExpired(utcNow);

    /// <summary>Active and not accepted, expired or not: what the inviter may still resend or cancel.</summary>
    public bool IsOpen => IsActive && !IsAccepted;

    /// <summary>One of <see cref="InviteStatuses"/>.</summary>
    public string StatusAt(DateTime utcNow)
    {
        if (IsAccepted)
        {
            return InviteStatuses.Accepted;
        }

        if (!IsActive)
        {
            return InviteStatuses.Inactive;
        }

        return IsExpired(utcNow) ? InviteStatuses.Expired : InviteStatuses.Pending;
    }

    /// <summary>
    /// Creates a new secret token for the e-mail link (32 random bytes, base64url) and starts a new validity period.
    /// Only its SHA-256 is kept, so any previous token stops working. The token is returned once, for the e-mail.
    /// </summary>
    public string IssueToken(DateTime utcNow)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(TokenBytes))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        TokenHash = HashToken(token);
        ExpiresAt = utcNow.Add(Lifetime);
        return token;
    }

    /// <summary>Lowercase hex SHA-256 of the UTF-8 token: the form <see cref="TokenHash"/> is stored and looked up in.</summary>
    public static string HashToken(string token)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public DomainResult LinkUser(UserId userId)
    {
        if (UserId.HasValue)
        {
            AddNotification(nameof(UserId), InviteErrorMessages.InviteAlreadyLinkedToUser, InviteErrorCode.InviteAlreadyLinkedToUser);
            return Validate();
        }

        if (!IsActive)
        {
            AddNotification(nameof(IsActive), InviteErrorMessages.InviteNotActive, InviteErrorCode.InviteNotActive);
            return Validate();
        }

        UserId = userId;
        return DomainResult.Success();
    }

    public DomainResult Accept()
    {
        if (!IsActive)
        {
            AddNotification(nameof(IsActive), InviteErrorMessages.InviteNotActive, InviteErrorCode.InviteNotActive);
            return Validate();
        }

        if (IsAccepted)
        {
            AddNotification(nameof(IsAccepted), InviteErrorMessages.InviteAlreadyAccepted, InviteErrorCode.InviteAlreadyAccepted);
            return Validate();
        }

        if (!UserId.HasValue)
        {
            AddNotification(nameof(UserId), InviteErrorMessages.InviteNotLinkedToUser, InviteErrorCode.InviteNotLinkedToUser);
            return Validate();
        }

        IsAccepted = true;
        IsActive = false;
        return DomainResult.Success();
    }

    public DomainResult Reject()
    {
        if (!IsActive)
        {
            AddNotification(nameof(IsActive), InviteErrorMessages.InviteNotActive, InviteErrorCode.InviteNotActive);
            return Validate();
        }

        if (IsAccepted)
        {
            AddNotification(nameof(IsAccepted), InviteErrorMessages.CannotRejectAcceptedInvite, InviteErrorCode.CannotRejectAcceptedInvite);
            return Validate();
        }

        IsActive = false;
        return DomainResult.Success();
    }

    public DomainResult Deactivate()
    {
        IsActive = false;
        return DomainResult.Success();
    }

    protected override DomainResult Validate()
    {
        AddNotification(AccountId.NotNull());

        // Deve ter Email OU UserId preenchido (pelo menos um)
        if (!UserId.HasValue && Email == null)
        {
            AddNotification(nameof(Email), InviteErrorMessages.InviteMustHaveEmailOrUserId, InviteErrorCode.InviteMustHaveEmailOrUserId);
        }

        return base.Validate();
    }
}

