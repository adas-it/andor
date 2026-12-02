namespace Andor.Authorizations.Domain.Permissions;

/// <summary>
/// An operation inside a budget, used as an authorization policy name: <c>[Authorize(Policy = "Reports.Export")]</c>.
/// It needs <see cref="Permission"/> from the member's role and, when set, <see cref="Feature"/> from the plan of the
/// budget's billing owner (ADR-0010). Limits are not checked here: they are checked where the resource is created.
/// </summary>
public sealed record AccountOperation(string Name, string Permission, string? Feature = null);

/// <summary>
/// Every operation endpoints can require. A new operation is a line here; no policy is registered per plan or per
/// endpoint.
/// </summary>
public static class AccountOperations
{
    public const string BudgetsView = "Budgets.View";
    public const string BudgetsEdit = "Budgets.Edit";
    public const string BudgetsDelete = "Budgets.Delete";
    public const string TransactionsView = "Transactions.View";
    public const string TransactionsCreate = "Transactions.Create";
    public const string TransactionsEdit = "Transactions.Edit";
    public const string TransactionsDelete = "Transactions.Delete";
    public const string CategoriesView = "Categories.View";
    public const string CategoriesCreate = "Categories.Create";
    public const string CategoriesEdit = "Categories.Edit";
    public const string CategoriesDelete = "Categories.Delete";
    public const string PaymentMethodsView = "PaymentMethods.View";
    public const string PaymentMethodsCreate = "PaymentMethods.Create";
    public const string PaymentMethodsEdit = "PaymentMethods.Edit";
    public const string PaymentMethodsDelete = "PaymentMethods.Delete";
    public const string ReportsView = "Reports.View";
    public const string ReportsExport = "Reports.Export";
    public const string ReportsAdvanced = "Reports.Advanced";
    public const string MembersView = "Members.View";
    public const string MembersInvite = "Members.Invite";
    public const string MembersManage = "Members.Manage";
    public const string BillingView = "Billing.View";
    public const string BillingManage = "Billing.Manage";
    public const string SettingsView = "Settings.View";
    public const string SettingsEdit = "Settings.Edit";
    public const string ChatView = "Chat.View";
    public const string ChatWrite = "Chat.Write";

    private static readonly Dictionary<string, AccountOperation> ByName = new AccountOperation[]
    {
        new(BudgetsView, AccountPermissions.Budgets.View),
        new(BudgetsEdit, AccountPermissions.Budgets.Edit),
        new(BudgetsDelete, AccountPermissions.Budgets.Delete),
        new(TransactionsView, AccountPermissions.Transactions.View),
        new(TransactionsCreate, AccountPermissions.Transactions.Create),
        new(TransactionsEdit, AccountPermissions.Transactions.Edit),
        new(TransactionsDelete, AccountPermissions.Transactions.Delete),
        new(CategoriesView, AccountPermissions.Categories.View),
        new(CategoriesCreate, AccountPermissions.Categories.Create),
        new(CategoriesEdit, AccountPermissions.Categories.Edit),
        new(CategoriesDelete, AccountPermissions.Categories.Delete),
        new(PaymentMethodsView, AccountPermissions.PaymentMethods.View),
        new(PaymentMethodsCreate, AccountPermissions.PaymentMethods.Create),
        new(PaymentMethodsEdit, AccountPermissions.PaymentMethods.Edit),
        new(PaymentMethodsDelete, AccountPermissions.PaymentMethods.Delete),
        new(ReportsView, AccountPermissions.Reports.View),
        new(ReportsExport, AccountPermissions.Reports.Export, Entitlements.EntitlementCatalog.Features.ReportsExport),
        new(ReportsAdvanced, AccountPermissions.Reports.View, Entitlements.EntitlementCatalog.Features.ReportsAdvanced),
        new(MembersView, AccountPermissions.Members.View),
        new(MembersInvite, AccountPermissions.Members.Invite),
        new(MembersManage, AccountPermissions.Members.Manage),
        new(BillingView, AccountPermissions.Billing.View),
        new(BillingManage, AccountPermissions.Billing.Manage),
        new(SettingsView, AccountPermissions.Settings.View),
        new(SettingsEdit, AccountPermissions.Settings.Edit),
        new(ChatView, AccountPermissions.Chat.View),
        new(ChatWrite, AccountPermissions.Chat.Write),
    }.ToDictionary(o => o.Name, StringComparer.Ordinal);

    public static IReadOnlyCollection<AccountOperation> All => ByName.Values;

    public static AccountOperation? Find(string? name) => name is null ? null : ByName.GetValueOrDefault(name);
}
