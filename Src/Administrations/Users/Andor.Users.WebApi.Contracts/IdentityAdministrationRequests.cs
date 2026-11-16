using System.ComponentModel.DataAnnotations;

namespace Andor.Users.WebApi.Contracts;

public sealed class UsersListRequest
{
    [MaxLength(256)]
    public string? Search { get; init; }

    [MaxLength(256)]
    public string? GroupId { get; init; }

    [RegularExpression("^(local|identityProvider)?$", ErrorMessage = "Source must be local or identityProvider.")]
    public string? Source { get; init; }

    [RegularExpression("^(active|disabled|locked|mustChangePassword)?$", ErrorMessage = "Status is not supported.")]
    public string? Status { get; init; }

    [Range(1, int.MaxValue)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 25;

    [RegularExpression("^(name|username|email|source|group|status|lastSignIn)$")]
    public string SortBy { get; init; } = "name";

    public bool Descending { get; init; }
}

public sealed class CreateLocalUserRequest
{
    [Required, StringLength(256, MinimumLength = 1)]
    public string FullName { get; init; } = string.Empty;

    [Required, StringLength(256, MinimumLength = 1)]
    public string UserName { get; init; } = string.Empty;

    [Required, EmailAddress, StringLength(254, MinimumLength = 3)]
    public string Email { get; init; } = string.Empty;

    [StringLength(1024)]
    public string? Description { get; init; }

    [Required, StringLength(256, MinimumLength = 1)]
    public string GroupId { get; init; } = string.Empty;

    [Required, StringLength(1024, MinimumLength = 1)]
    public string Password { get; init; } = string.Empty;

    public bool Enabled { get; init; } = true;
    public bool MustChangePassword { get; init; } = true;
}

public sealed class ResetLocalUserPasswordRequest
{
    [Required, StringLength(1024, MinimumLength = 1)]
    public string Password { get; init; } = string.Empty;

    public bool MustChangePassword { get; init; } = true;
}
