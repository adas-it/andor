namespace Andor.Accounts.Contracts.Invites.Responses;

public record InviteOutput
{
    public string Id { get; set; } = string.Empty;
    public string AccountId { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? UserId { get; set; }
    public int PermissionKey { get; set; }
    public string PermissionName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public bool IsAccepted { get; set; }

    /// <summary>pending | expired | accepted | inactive (declined or cancelled). Only pending invites take a seat.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>When the invite was created (UTC).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>When the invite stops being valid (UTC); a resend moves it to 7 days from the resend.</summary>
    public DateTime ExpiresAt { get; set; }
}
