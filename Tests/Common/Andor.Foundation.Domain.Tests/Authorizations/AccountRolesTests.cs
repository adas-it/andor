using Andor.Authorizations.Domain.Permissions;

namespace Andor.Foundation.Domain.Tests.Authorizations;

public class AccountRolesTests
{
    [Fact]
    public void PermissionKeys_AreUnique()
    {
        var keys = AccountPermissions.All.Select(p => p.Key).ToList();

        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void PermissionKeys_AreAreaDotAction()
        => Assert.All(AccountPermissions.All, p => Assert.Equal($"{p.Area}.{p.Action}", p.Key));

    [Fact]
    public void EveryRole_HasDefaults_WithKnownPermissionsOnly()
    {
        foreach (var role in AccountRoles.All)
        {
            Assert.True(AccountRoles.DefaultPermissions.ContainsKey(role));
            Assert.All(AccountRoles.DefaultPermissions[role], key => Assert.True(AccountPermissions.IsKnown(key), key));
        }
    }

    [Fact]
    public void Owner_IsLocked_AndHasEveryPermission()
    {
        Assert.True(AccountRoles.IsLocked(AccountRoles.Owner));
        Assert.False(AccountRoles.IsLocked(AccountRoles.Editor));
        Assert.Equal(AccountPermissions.All.Count, AccountRoles.DefaultPermissions[AccountRoles.Owner].Count);
    }

    [Fact]
    public void Viewer_DefaultsAreReadOnly_ButCanWriteInTheChat()
        // Spec chat-conta: every member talks in the account's chat, Viewer included; everything else stays read-only.
        => Assert.All(AccountRoles.DefaultPermissions[AccountRoles.Viewer].Where(key => key != AccountPermissions.Chat.Write),
            key => Assert.EndsWith(".view", key));

    [Fact]
    public void Viewer_Defaults_CanReadAndWriteTheChat()
    {
        Assert.Contains(AccountPermissions.Chat.View, AccountRoles.DefaultPermissions[AccountRoles.Viewer]);
        Assert.Contains(AccountPermissions.Chat.Write, AccountRoles.DefaultPermissions[AccountRoles.Viewer]);
    }

    [Theory]
    [InlineData(AccountPermissions.Members.Invite)]
    [InlineData(AccountPermissions.Members.Manage)]
    [InlineData(AccountPermissions.Budgets.Delete)]
    [InlineData(AccountPermissions.Billing.Manage)]
    public void Editor_Defaults_KeepOwnerOnlyOperations(string ownerOnly)
        => Assert.DoesNotContain(ownerOnly, AccountRoles.DefaultPermissions[AccountRoles.Editor]);

    [Theory]
    [InlineData(AccountPermissions.Transactions.Create)]
    [InlineData(AccountPermissions.Categories.Create)]
    [InlineData(AccountPermissions.PaymentMethods.Create)]
    public void Editor_Defaults_KeepTodaysEditorOperations(string permission)
        => Assert.Contains(permission, AccountRoles.DefaultPermissions[AccountRoles.Editor]);
}
