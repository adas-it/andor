namespace Andor.Users.WebApi.Accounts;

/// <summary>Account, password, lockout and MFA rules bound from the <c>Identity</c> configuration section.</summary>
public sealed class AccountOptions
{
    public const string SectionName = "Identity";

    /// <summary>Groups whose members may sign in to the administration portal and call the administration API.</summary>
    public string[] AdministratorGroups { get; set; } = ["Administrador", "Administrador Senior"];

    /// <summary>Groups offered when creating users, besides any group already assigned to a user.</summary>
    public string[] Groups { get; set; } = ["User", "Administrador", "Administrador Senior"];

    public PasswordPolicyOptions PasswordPolicy { get; set; } = new();

    public LockoutOptions Lockout { get; set; } = new();

    public MfaOptions Mfa { get; set; } = new();

    public bool IsAdministratorGroup(string? group)
        => group is not null && AdministratorGroups.Contains(group, StringComparer.OrdinalIgnoreCase);

    public bool IsMfaRequired(ApplicationUser user)
        => Mfa.RequireForAll
            || (Mfa.RequiredGroups ?? AdministratorGroups).Contains(user.Group, StringComparer.OrdinalIgnoreCase);
}

public sealed class PasswordPolicyOptions
{
    public int MinimumLength { get; set; } = 10;

    /// <summary>Requires uppercase, lowercase, digit and symbol characters.</summary>
    public bool RequireStrongPassword { get; set; } = true;

    /// <summary>How many previous passwords cannot be reused. Zero disables the check.</summary>
    public int HistorySize { get; set; } = 3;
}

public sealed class LockoutOptions
{
    public int MaxFailedAttempts { get; set; } = 10;

    public int DurationMinutes { get; set; } = 15;
}

public sealed class MfaOptions
{
    /// <summary>Requires TOTP for every interactive sign-in.</summary>
    public bool RequireForAll { get; set; }

    /// <summary>Groups that must use TOTP at interactive sign-in. Defaults to the administrator groups.</summary>
    public string[]? RequiredGroups { get; set; }

    /// <summary>
    /// Rejects the resource-owner password grant for users with MFA enabled, since that grant cannot carry a second factor.
    /// </summary>
    public bool BlockPasswordGrantWhenEnabled { get; set; }
}
