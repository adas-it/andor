namespace Andor.Admin.Web.Shell;

/// <summary>A sidebar entry. <see cref="Href"/> is base-relative (no leading slash) so the app works under a path base.</summary>
public sealed record NavItem(string Title, string Href, string Icon, string Description);

public sealed record NavGroup(string Title, IReadOnlyList<NavItem> Items);

/// <summary>Information architecture of the shell (DESIGN.md §12.3).</summary>
public static class NavCatalog
{
    public static NavItem Dashboard { get; } =
        new("Dashboard", "", "layout-dashboard", "System overview.");

    public static IReadOnlyList<NavGroup> Groups { get; } =
    [
        new("Overview", [Dashboard]),
        new("Identity",
        [
            new("Users", "users", "user", "Manage local user accounts."),
            new("Identity providers", "identity-providers", "id-card", "Configure external identity providers for sign-in."),
            new("Group mapping", "group-mapping", "link", "Map directory and identity-provider groups to user groups."),
        ]),
        new("Messaging",
        [
            new("Communications", "communications", "mail", "Edit message templates, send tests and publish."),
        ]),
        new("Subscription",
        [
            new("Plans", "plans", "credit-card", "Plan prices, features and limits."),
            new("Account roles", "account-roles", "shield-check", "What owners, editors and viewers may do in a budget."),
        ]),
        new("System configuration",
        [
            new("Client applications", "client-applications", "key-round", "Review client applications registered with Identity."),
            new("Vault", "vault", "vault", "Encrypted secrets that services load at startup."),
            new("Audit", "audit", "scroll-text", "Review configuration changes and administrative actions."),
        ]),
    ];

    private static readonly char[] QueryOrFragmentStart = ['?', '#'];

    public static IEnumerable<NavItem> All => Groups.SelectMany(g => g.Items);

    /// <summary>Finds the item for a base-relative path such as <c>users</c> or <c>users/42?tab=x</c>.</summary>
    public static NavItem? Find(string baseRelativePath)
    {
        var path = baseRelativePath.Split(QueryOrFragmentStart)[0].Trim('/');
        if (path.Length == 0)
        {
            return Dashboard;
        }

        var first = path.Split('/')[0];
        return All.FirstOrDefault(i => i.Href.Length > 0 && string.Equals(i.Href, first, StringComparison.OrdinalIgnoreCase));
    }
}

public static class NavLocalization
{
    public static string ItemKey(NavItem item) => item.Href switch
    {
        "" => "Dashboard",
        "users" => "Users",
        "identity-providers" => "IdentityProviders",
        "group-mapping" => "GroupMapping",
        "client-applications" => "ClientApplications",
        "vault" => "Vault",
        "audit" => "Audit",
        "communications" => "Communications",
        "plans" => "Plans",
        "account-roles" => "AccountRoles",
        _ => throw new ArgumentOutOfRangeException(nameof(item), item.Href, "Unknown navigation item.")
    };

    public static string GroupKey(NavGroup group) => group.Title switch
    {
        "Overview" => "Overview",
        "Identity" => "Identity",
        "Messaging" => "Messaging",
        "Subscription" => "Subscription",
        "System configuration" => "SystemConfiguration",
        _ => throw new ArgumentOutOfRangeException(nameof(group), group.Title, "Unknown navigation group.")
    };
}