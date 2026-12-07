namespace Andor.Authorizations.Domain.Permissions;

/// <summary>One operation a member may perform inside a budget (the Budget context's <c>Account</c>).</summary>
/// <param name="Key">Stable identifier stored in the database; never rename it.</param>
/// <param name="Area">Row of the "Account roles" matrix.</param>
/// <param name="Action">Column of the matrix (view, create, edit, delete, export, invite, manage).</param>
public sealed record PermissionDefinition(string Key, string Area, string Action);

/// <summary>
/// Catalog of permissions inside a budget (ADR-0010). Permissions belong to account roles, never to plans and never to
/// the global Identity groups. Creating a budget is not listed: it is not done inside a budget and only plan limits apply.
/// </summary>
public static class AccountPermissions
{
    public static class Budgets
    {
        public const string View = "budgets.view";
        public const string Edit = "budgets.edit";
        public const string Delete = "budgets.delete";
    }

    public static class Transactions
    {
        public const string View = "transactions.view";
        public const string Create = "transactions.create";
        public const string Edit = "transactions.edit";
        public const string Delete = "transactions.delete";
    }

    /// <summary>Categories and sub-categories.</summary>
    public static class Categories
    {
        public const string View = "categories.view";
        public const string Create = "categories.create";
        public const string Edit = "categories.edit";
        public const string Delete = "categories.delete";
    }

    public static class PaymentMethods
    {
        public const string View = "payment_methods.view";
        public const string Create = "payment_methods.create";
        public const string Edit = "payment_methods.edit";
        public const string Delete = "payment_methods.delete";
    }

    public static class Reports
    {
        public const string View = "reports.view";
        public const string Export = "reports.export";
    }

    public static class Members
    {
        public const string View = "members.view";
        public const string Invite = "members.invite";

        /// <summary>Change a member's role, remove a member, cancel an invite.</summary>
        public const string Manage = "members.manage";
    }

    public static class Billing
    {
        public const string View = "billing.view";
        public const string Manage = "billing.manage";
    }

    /// <summary>Chat of the account (spec chat-conta): every role reads and writes by default; not a plan entitlement.</summary>
    public static class Chat
    {
        public const string View = "chat.view";
        public const string Write = "chat.write";
    }

    public static class Settings
    {
        public const string View = "settings.view";
        public const string Edit = "settings.edit";
    }

    /// <summary>A key is <c>area.action</c>.</summary>
    private static PermissionDefinition Define(string key)
    {
        var dot = key.IndexOf('.');
        return new PermissionDefinition(key, key[..dot], key[(dot + 1)..]);
    }

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        Define(Budgets.View),
        Define(Budgets.Edit),
        Define(Budgets.Delete),
        Define(Transactions.View),
        Define(Transactions.Create),
        Define(Transactions.Edit),
        Define(Transactions.Delete),
        Define(Categories.View),
        Define(Categories.Create),
        Define(Categories.Edit),
        Define(Categories.Delete),
        Define(PaymentMethods.View),
        Define(PaymentMethods.Create),
        Define(PaymentMethods.Edit),
        Define(PaymentMethods.Delete),
        Define(Reports.View),
        Define(Reports.Export),
        Define(Members.View),
        Define(Members.Invite),
        Define(Members.Manage),
        Define(Billing.View),
        Define(Billing.Manage),
        Define(Settings.View),
        Define(Settings.Edit),
        Define(Chat.View),
        Define(Chat.Write),
    ];

    private static readonly HashSet<string> Keys = All.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);

    public static bool IsKnown(string key) => Keys.Contains(key);
}
