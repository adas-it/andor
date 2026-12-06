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
}
