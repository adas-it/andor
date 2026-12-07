namespace Andor.Authorizations.Domain.Permissions;

/// <summary>
/// Roles of a member inside a budget, matching the Budget context's <c>PermissionType</c> names. The role → permission
/// matrix is configured in the Admin Portal ("Account roles"); <see cref="DefaultPermissions"/> is the initial seed.
/// </summary>
public static class AccountRoles
{
    public const string Owner = "owner";
    public const string Editor = "editor";
    public const string Viewer = "viewer";

    public static IReadOnlyList<string> All { get; } = [Owner, Editor, Viewer];

    /// <summary><see cref="Owner"/> always has every permission and cannot be edited.</summary>
    public static bool IsLocked(string role) => string.Equals(role, Owner, StringComparison.Ordinal);

    /// <summary>
    /// Initial matrix. It keeps today's hard-coded behavior of <c>Account</c> (editors create categories, payment
    /// methods and movements; only owners manage members and delete) and takes the remaining cells from the prototype.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> DefaultPermissions { get; } =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            [Owner] = AccountPermissions.All.Select(p => p.Key).ToHashSet(StringComparer.Ordinal),
            [Editor] = new HashSet<string>(StringComparer.Ordinal)
            {
                AccountPermissions.Budgets.View,
                AccountPermissions.Budgets.Edit,
                AccountPermissions.Transactions.View,
                AccountPermissions.Transactions.Create,
                AccountPermissions.Transactions.Edit,
                AccountPermissions.Transactions.Delete,
                AccountPermissions.Categories.View,
                AccountPermissions.Categories.Create,
                AccountPermissions.Categories.Edit,
                AccountPermissions.PaymentMethods.View,
                AccountPermissions.PaymentMethods.Create,
                AccountPermissions.PaymentMethods.Edit,
                AccountPermissions.Reports.View,
                AccountPermissions.Members.View,
                AccountPermissions.Chat.View,
                AccountPermissions.Chat.Write,
            },
            [Viewer] = new HashSet<string>(StringComparer.Ordinal)
            {
                AccountPermissions.Budgets.View,
                AccountPermissions.Transactions.View,
                AccountPermissions.Categories.View,
                AccountPermissions.PaymentMethods.View,
                AccountPermissions.Reports.View,
                AccountPermissions.Members.View,
                AccountPermissions.Chat.View,
                AccountPermissions.Chat.Write,
            },
        };
}
