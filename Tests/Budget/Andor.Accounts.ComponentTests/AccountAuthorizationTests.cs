using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Categories;
using Andor.Accounts.Contracts.Entitlements;
using Andor.Accounts.Contracts.Invites;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.RestApi;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Features = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Features;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// ADR-0010 end to end through the real policies: Allowed = member ∧ role permission ∧ plan feature, with the plan of
/// the budget's billing owner. Each test has its own factory (own database and caches).
/// </summary>
public sealed class AccountAuthorizationTests : IAsyncLifetime
{
    private static readonly PlanSnapshotInput Free = Plan("free", "Free", true, export: false, members: 3, transactions: 100);
    private static readonly PlanSnapshotInput Pro = Plan("pro", "Pro", false, export: true, members: 3, transactions: 1_000);
    private static readonly PlanSnapshotInput Plus = Plan("plus", "Plus", false, export: true, members: 6, transactions: null);

    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, Free, Pro, Plus);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Export_WithPermissionAndEntitlement_IsAllowed()
    {
        var (accountId, owner, ownerUser) = await CreateBudgetAsync();
        await _factory.PublishSubscriptionAsync(ownerUser.Id, "pro", "Active");

        (await owner.PostAsync($"v1/account/{accountId}/reports/export", null, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Export_WithPermissionButWithoutEntitlement_IsForbiddenWithAPlanError()
    {
        var (accountId, owner, _) = await CreateBudgetAsync();

        var response = await owner.PostAsync($"v1/account/{accountId}/reports/export", null, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ErrorCodeAsync(response)).Should().Be(16_003);
    }

    [Fact]
    public async Task Export_WithEntitlementButWithoutPermission_IsForbiddenWithARoleError()
    {
        var (accountId, owner, ownerUser) = await CreateBudgetAsync();
        await _factory.PublishSubscriptionAsync(ownerUser.Id, "pro", "Active");
        var viewer = await AddMemberAsync(owner, accountId, PermissionType.Viewer);

        var response = await viewer.PostAsync($"v1/account/{accountId}/reports/export", null, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ErrorCodeAsync(response)).Should().Be(16_002);
    }

    [Fact]
    public async Task Export_ByAUserOutsideTheBudget_IsNotFound()
    {
        var (accountId, _, ownerUser) = await CreateBudgetAsync();
        await _factory.PublishSubscriptionAsync(ownerUser.Id, "plus", "Active");
        using var outsider = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Users"));

        (await outsider.PostAsync($"v1/account/{accountId}/reports/export", null, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await outsider.GetAsync($"v1/me/entitlements?accountId={accountId}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task MembersShareTheBillingOwnersPlan_AndPlanChangesApplyWithoutANewToken()
    {
        var (accountId, owner, ownerUser) = await CreateBudgetAsync();
        var editor = await AddMemberAsync(owner, accountId, PermissionType.Editor);

        var free = await EntitlementsAsync(editor, accountId);
        await _factory.PublishSubscriptionAsync(ownerUser.Id, "plus", "Active");
        var plus = await EntitlementsAsync(editor, accountId);
        await _factory.PublishSubscriptionAsync(ownerUser.Id, "plus", "Canceled");
        var cancelled = await EntitlementsAsync(editor, accountId);

        free.Plan.Code.Should().Be("free");
        free.IsBillingOwner.Should().BeFalse();
        free.Role.Should().Be("editor");
        plus.Plan.Code.Should().Be("plus");
        plus.Features[Features.ReportsExport].Should().BeTrue();
        plus.Limits[Limits.MonthlyTransactionsMax].Should().BeNull("unlimited is serialized as null");
        cancelled.Plan.Code.Should().Be("free");
    }

    [Fact]
    public async Task Entitlements_ShowUsage_EvenAboveALoweredLimit()
    {
        var (accountId, owner, _) = await CreateBudgetAsync();
        _ = await AddMemberAsync(owner, accountId, PermissionType.Viewer);
        _ = await AddMemberAsync(owner, accountId, PermissionType.Viewer);

        // An administrator lowers the Free plan to one member: nobody is removed, but nobody new can join.
        await _factory.PublishPlansAsync(2, Free with { Limits = new Dictionary<string, long?>(Free.Limits) { [Limits.MembersMax] = 1 } },
            Pro, Plus);
        var entitlements = await EntitlementsAsync(owner, accountId);
        var invite = await owner.PostAsJsonAsync($"v1/account/{accountId}/invites",
            new InviteInput("late@example.com", null, PermissionType.Viewer.Key), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        entitlements.Limits[Limits.MembersMax].Should().Be(1);
        entitlements.Usage[Limits.MembersMax].Should().Be(3, "nothing is removed when usage is above the limit");
        entitlements.Usage[Limits.BudgetsMax].Should().Be(1);
        invite.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(invite)).Should().Be(16_004);
    }

    [Fact]
    public async Task Viewer_CannotCreateCategories_EditorCan()
    {
        var (accountId, owner, _) = await CreateBudgetAsync();
        var viewer = await AddMemberAsync(owner, accountId, PermissionType.Viewer);
        var editor = await AddMemberAsync(owner, accountId, PermissionType.Editor);
        var input = new CreateCategoryInput { Name = "Groceries", Description = "Food", TypeId = MovementType.MoneySpending.Key };

        (await viewer.PostAsJsonAsync($"v1/account/{accountId}/category", input, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await editor.PostAsJsonAsync($"v1/account/{accountId}/category", input, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GrantingAndRevokingARolePermission_AppliesAtOnce_AndIsAudited()
    {
        var (accountId, owner, _) = await CreateBudgetAsync();
        var viewer = await AddMemberAsync(owner, accountId, PermissionType.Viewer);
        using var admin = AdminClient();
        var input = new CreateCategoryInput { Name = "Travel", Description = "Trips", TypeId = MovementType.MoneySpending.Key };
        var viewerDefaults = (await RolesAsync(admin)).Roles.Single(r => r.Role == "viewer").Permissions;

        (await admin.PutAsJsonAsync("v1/account-roles/viewer",
            new UpdateAccountRoleInput([.. viewerDefaults, "categories.create"]), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var granted = await viewer.PostAsJsonAsync($"v1/account/{accountId}/category", input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        (await admin.PutAsJsonAsync("v1/account-roles/viewer", new UpdateAccountRoleInput(viewerDefaults), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var revoked = await viewer.PostAsJsonAsync($"v1/account/{accountId}/category", input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        granted.StatusCode.Should().Be(HttpStatusCode.OK);
        revoked.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var changes = await ReadAsync<List<AccountRoleChangeOutput>>(await admin.GetAsync("v1/account-roles/changes", TestContext.Current.CancellationToken));
        changes.Should().HaveCount(2);
        changes.Should().Contain(c => c.Added.Contains("categories.create"));
        changes.Should().Contain(c => c.Removed.Contains("categories.create"));
    }

    [Fact]
    public async Task RoleMatrix_IsOnlyForPlatformAdministrators_AndTheOwnerIsLocked()
    {
        using var endUser = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Users"));
        endUser.SetTestScopes(AccountsPolicies.AdminScope);
        using var admin = AdminClient();

        (await endUser.PutAsJsonAsync("v1/account-roles/viewer", new UpdateAccountRoleInput(["budgets.view"]), TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin.PutAsJsonAsync("v1/account-roles/owner", new UpdateAccountRoleInput(["budgets.view"]), TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.PutAsJsonAsync("v1/account-roles/viewer", new UpdateAccountRoleInput(["billing.delete"]), TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await RolesAsync(admin)).Roles.Single(r => r.Role == "owner").Locked.Should().BeTrue();
    }

    [Fact]
    public async Task Seed_ByARoleThatCanCreateCategoriesButNotPaymentMethods_IsForbidden()
    {
        var (accountId, owner, _) = await CreateBudgetAsync();
        var viewer = await AddMemberAsync(owner, accountId, PermissionType.Viewer);
        using var admin = AdminClient();
        // the defaults create payment methods as well as categories
        (await admin.PutAsJsonAsync("v1/account-roles/viewer", new UpdateAccountRoleInput(["categories.create"]),
            TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var response = await viewer.PostAsync($"v1/account/{accountId}/seed", null, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task StoppingARecurringMovement_TakesTheRightToDelete_NotOnlyToEdit()
    {
        var (accountId, owner, _) = await CreateBudgetAsync();
        var editor = await AddMemberAsync(owner, accountId, PermissionType.Editor);
        using var admin = AdminClient();
        var url = $"v1/account/{accountId}/recurring-movement/{Guid.NewGuid()}";
        var editorDefaults = (await RolesAsync(admin)).Roles.Single(r => r.Role == "editor").Permissions;

        (await admin.PutAsJsonAsync("v1/account-roles/editor", new UpdateAccountRoleInput([.. editorDefaults.Where(p => p != "transactions.delete")]),
            TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var withoutDelete = await editor.DeleteAsync(url, TestContext.Current.CancellationToken);
        (await admin.PutAsJsonAsync("v1/account-roles/editor", new UpdateAccountRoleInput(editorDefaults), TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();
        var withDelete = await editor.DeleteAsync(url, TestContext.Current.CancellationToken);

        withoutDelete.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        withDelete.StatusCode.Should().NotBe(HttpStatusCode.Forbidden, "the right is there: what is left to say is that the recurrence does not exist");
    }

    [Fact]
    public async Task UpdateDetails_ByAViewer_IsForbidden()
    {
        var (accountId, owner, _) = await CreateBudgetAsync();
        var viewer = await AddMemberAsync(owner, accountId, PermissionType.Viewer);

        var response = await viewer.PutAsJsonAsync($"v1/account/{accountId}/update-details",
            new { name = "Hijacked", description = "x", currencyId = Guid.NewGuid() }, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private HttpClient AdminClient()
    {
        var client = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Admin"));
        client.SetTestScopes(AccountsPolicies.AdminScope);
        return client;
    }

    private async Task<(Guid AccountId, HttpClient Owner, TestUser OwnerUser)> CreateBudgetAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var currency = await scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>()
            .GetByIsoAsync("BRL", CancellationToken.None);

        var user = new TestUser(Guid.NewGuid(), "Users");
        var client = _factory.CreateAuthenticatedClient(user);
        var created = await ReadAsync<AccountOutput>(await client.PostAsJsonAsync("v1/Account",
            new AccountInput("Family", currency!.Id.ToString()), ComponentTestJson.Options));
        return (Guid.Parse(created.Id), client, user);
    }

    /// <summary>Invites a new user with <paramref name="role"/> and accepts as that user.</summary>
    private async Task<HttpClient> AddMemberAsync(HttpClient owner, Guid accountId, PermissionType role)
    {
        var user = new TestUser(Guid.NewGuid(), "Users");
        (await owner.PostAsJsonAsync($"v1/account/{accountId}/invites", new InviteInput(null, user.Id, role.Key),
            ComponentTestJson.Options)).EnsureSuccessStatusCode();
        var invites = await ReadAsync<ListInviteOutput>(await owner.GetAsync($"v1/account/{accountId}/invites"));
        var invite = invites.Items.Single(i => i.UserId == user.Id.ToString() || i.UserId == user.Id.ToString("D"));

        var client = _factory.CreateAuthenticatedClient(user);
        (await client.PostAsJsonAsync($"v1/account/{accountId}/invites/{invite.Id}/answer", new AnswerInviteInput(true),
            ComponentTestJson.Options)).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<AccountEntitlementsOutput> EntitlementsAsync(HttpClient client, Guid accountId)
        => await ReadAsync<AccountEntitlementsOutput>(await client.GetAsync($"v1/me/entitlements?accountId={accountId}"));

    private static async Task<AccountRolesOutput> RolesAsync(HttpClient admin)
        => await ReadAsync<AccountRolesOutput>(await admin.GetAsync("v1/account-roles"));

    private static async Task<int> ErrorCodeAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var code = document.RootElement.GetProperty("errors")[0].GetProperty("code");
        return code.ValueKind == JsonValueKind.Object ? code.GetProperty("value").GetInt32() : code.GetInt32();
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) where T : class
    {
        var body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue($"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<DefaultResponse<T>>(body, ComponentTestJson.Options)!.Data!;
    }

    private static PlanSnapshotInput Plan(string code, string name, bool isDefault, bool export, long members, long? transactions)
        => new(code, name, isDefault,
            new Dictionary<string, bool>
            {
                [Features.ReportsExport] = export,
                [Features.ReportsAdvanced] = false,
                [Features.BankingAutoImport] = export,
                [Features.SupportPriority] = false,
            },
            new Dictionary<string, long?>
            {
                [Limits.BudgetsMax] = 3,
                [Limits.MembersMax] = members,
                [Limits.CustomCategoriesMax] = 5,
                [Limits.MonthlyTransactionsMax] = transactions,
                [Limits.HistoryMonths] = 12,
                [Limits.AttachmentsStorageMb] = 50,
            });
}
