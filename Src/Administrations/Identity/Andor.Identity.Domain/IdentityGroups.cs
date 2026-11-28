namespace Andor.Identity.Domain;

/// <summary>Well-known groups and claim names of the identity context.</summary>
public static class IdentityGroups
{
    /// <summary>Administrators of the platform. Membership is only changed by authorized administrator operations.</summary>
    public const string Admin = "Admin";

    /// <summary>Default group: every account belongs to it from creation and it cannot be removed.</summary>
    public const string Users = "Users";

    /// <summary>Multi-valued claim carrying every group of the account in access and identity tokens.</summary>
    public const string ClaimType = "groups";

    /// <summary>Group names used before the <see cref="Admin"/>/<see cref="Users"/> groups existed.</summary>
    public const string LegacyUser = "User";

    /// <summary>
    /// Former administrator groups. The startup seed moves their members (and external group mappings) to
    /// <see cref="Admin"/> and deletes them: there is a single administrator group.
    /// </summary>
    public static readonly IReadOnlyList<string> LegacyAdministrators = ["Administrador", "Administrador Senior"];
}

/// <summary>A group that exists in the identity context. Authorization is based on groups; plans and entitlements are a separate concern.</summary>
public sealed class IdentityGroup
{
    public string Name { get; set; } = "";

    public string? Description { get; set; }

    /// <summary>System groups are created at startup and cannot be removed.</summary>
    public bool IsSystem { get; set; }
}

/// <summary>Membership of an account in a group, with the reason it exists.</summary>
public sealed class UserGroup
{
    public Guid UserId { get; set; }

    public string Group { get; set; } = "";

    /// <summary>One of <see cref="UserGroupSources"/>; external memberships are owned by the provider's group mappings.</summary>
    public string Source { get; set; } = UserGroupSources.System;

    public DateTime AddedAt { get; set; }
}

public static class UserGroupSources
{
    /// <summary>Default membership granted automatically.</summary>
    public const string System = "system";

    /// <summary>Added by an authorized administrator operation (or when an administrator created the account).</summary>
    public const string Administrator = "administrator";

    /// <summary>Migrated from the former single group of the account.</summary>
    public const string Legacy = "legacy";

    public const string ExternalPrefix = "external:";

    public static string External(string provider) => ExternalPrefix + provider;

    public static bool IsExternal(string? source) => source?.StartsWith(ExternalPrefix, StringComparison.Ordinal) == true;
}
