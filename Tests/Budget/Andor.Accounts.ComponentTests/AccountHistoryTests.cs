using System.Net;
using System.Net.Http.Json;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.Invites;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.RestApi;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Spec configuracoes-conta: account history, member operations and the account list fields.</summary>
public sealed class AccountHistoryTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static async Task<AccountHistoryOutput> HistoryAsync(HttpClient client, Guid accountId, string query = "", string lang = "pt-BR")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"v1/account/{accountId}/history?take=50{query}");
        request.Headers.AcceptLanguage.ParseAdd(lang);
        return await ReadAsync<AccountHistoryOutput>(await client.SendAsync(request));
    }

    private static async Task<FinancialMovementOutput> MovementAsync(HttpClient owner, Guid accountId, string name, decimal value)
    {
        var category = await CreateCategoryAsync(owner, accountId, $"Cat {name}");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Sub");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = $"Débito {name}", Kind = 2 });
        return await ReadAsync<FinancialMovementOutput>(await owner.PostAsJsonAsync($"v1/account/{accountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = DateTime.UtcNow, Name = name, Value = value, SubCategoryId = Guid.Parse(sub.Id), PaymentMethodId = Guid.Parse(debit.Id),
                StatusId = 1,
            }, ComponentTestJson.Options));
    }

    [Fact]
    public async Task Details_Classification_AndMovements_AllShowUp_NewestFirst_WithDiffs()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var account = await ReadAsync<AccountOutput>(await owner.GetAsync($"v1/account/{accountId}", TestContext.Current.CancellationToken));
        (await owner.PutAsJsonAsync($"v1/account/{accountId}/update-details",
            new { name = "Casa Oliveira", description = "Contas da casa", currencyId = account.Currency.Id }, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();
        var movement = await MovementAsync(owner, accountId, "CONTINENTE", 86.40m);
        (await owner.DeleteAsync($"v1/account/{accountId}/financial-movement/{movement.Id}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var history = await HistoryAsync(owner, accountId);

        history.Items.Should().BeInDescendingOrder(i => i.OccurredAt);
        var updated = history.Items.Single(i => i.Kind == "account" && i.Action == "updated");
        updated.Diffs.Should().Contain(d => d.Field == "name" && d.From == "Family" && d.To == "Casa Oliveira");
        updated.Text.Should().Be("alterou os dados da conta");
        history.Items.Should().Contain(i => i.Kind == "account" && i.Action == "created");
        history.Items.Should().Contain(i => i.Kind == "categories" && i.Action == "category_created" && i.Text.Contains("Cat CONTINENTE"));
        var deleted = history.Items.Single(i => i.Source == "movement" && i.Action == "deleted");
        deleted.Text.Should().Be("excluiu o movimento \"CONTINENTE\" (R$ 86,40)");
        deleted.Icon.Should().Be("deleted");
        deleted.Restorable.Should().BeTrue();
        deleted.RestoreUntil.Should().BeCloseTo(DateTime.UtcNow.AddDays(30), TimeSpan.FromMinutes(5));
        deleted.Ref!.Type.Should().Be("movement");
        history.Last30Days.Should().Be(history.Items.Count);

        var english = await HistoryAsync(owner, accountId, lang: "en-US");
        english.Items.Single(i => i.Action == "deleted").Text.Should().StartWith("deleted the movement \"CONTINENTE\"");
        var spanish = await HistoryAsync(owner, accountId, lang: "es");
        spanish.Items.Single(i => i.Action == "deleted").Text.Should().StartWith("eliminó el movimiento");
    }

    [Fact]
    public async Task Filters_ByKind_AndMember_AndTheCursorPaginatesWithoutRepeating()
    {
        var (accountId, owner, ownerUser) = await Api.CreateBudgetAsync();
        _ = await MovementAsync(owner, accountId, "A", 1);
        _ = await MovementAsync(owner, accountId, "B", 2);

        var movements = await HistoryAsync(owner, accountId, "&kind=movements");
        movements.Items.Should().OnlyContain(i => i.Kind == "movements");
        movements.Items.Should().HaveCount(2);
        (await HistoryAsync(owner, accountId, "&kind=categories")).Items.Should().OnlyContain(i => i.Kind == "categories");
        (await HistoryAsync(owner, accountId, $"&memberId={Guid.NewGuid()}")).Items.Should().BeEmpty();
        (await HistoryAsync(owner, accountId, $"&memberId={ownerUser.Id}")).Items.Should().NotBeEmpty();

        var all = (await HistoryAsync(owner, accountId)).Items.Select(i => i.Id).ToList();
        var seen = new List<string>();
        string? cursor = null;
        do
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"v1/account/{accountId}/history?take=3{(cursor is null ? "" : $"&before={Uri.EscapeDataString(cursor)}")}");
            var page = await ReadAsync<AccountHistoryOutput>(await owner.SendAsync(request, TestContext.Current.CancellationToken));
            seen.AddRange(page.Items.Select(i => i.Id));
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        seen.Should().Equal(all);
    }

    [Fact]
    public async Task Members_InviteCancel_RoleChange_Remove_AreRecorded_AndViewerCannotRestore()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var (viewer, viewerUser) = await Api.AddMemberAsync(owner, accountId, PermissionType.Viewer);
        var (editor, editorUser) = await Api.AddMemberAsync(owner, accountId, PermissionType.Editor);

        (await owner.PostAsJsonAsync($"v1/account/{accountId}/invites", new InviteInput("ana@example.com", null, PermissionType.Editor.Key),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var invites = await ReadAsync<ListInviteOutput>(await owner.GetAsync($"v1/account/{accountId}/invites", TestContext.Current.CancellationToken));
        var pending = invites.Items.Single(i => i.Email == "ana@example.com");
        (await owner.DeleteAsync($"v1/account/{accountId}/invites/{pending.Id}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await owner.PutAsJsonAsync($"v1/account/{accountId}/members/{editorUser.Id}", new ChangeMemberRoleInput(PermissionType.Viewer.Key),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await owner.DeleteAsync($"v1/account/{accountId}/members/{editorUser.Id}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var movement = await MovementAsync(owner, accountId, "PINGO", 10);
        (await owner.DeleteAsync($"v1/account/{accountId}/financial-movement/{movement.Id}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var members = (await HistoryAsync(viewer, accountId, "&kind=members")).Items;
        members.Should().Contain(i => i.Action == "invited" && i.Text == "convidou ana@example.com");
        members.Should().Contain(i => i.Action == "invite_cancelled");
        var role = members.Single(i => i.Action == "role_changed");
        role.Diffs.Single().Should().Be(new HistoryDiffOutput("role", "Editor", "Leitor"));
        members.Should().Contain(i => i.Action == "removed");

        var asViewer = await HistoryAsync(viewer, accountId);
        asViewer.Items.Single(i => i.Action == "deleted").Restorable.Should().BeFalse("restoring needs Transactions.Delete");

        var account = await ReadAsync<AccountOutput>(await owner.GetAsync($"v1/account/{accountId}", TestContext.Current.CancellationToken));
        account.MemberCount.Should().Be(2);
        account.MyRole.Should().Be(PermissionType.Owner.Key);
        account.IsBillingOwner.Should().BeTrue();
        account.Participants.Should().Contain(p => p.Id == viewerUser.Id.ToString());

        (await viewer.DeleteAsync($"v1/account/{accountId}/members/{viewerUser.Id}", TestContext.Current.CancellationToken)).StatusCode
            .Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.BadRequest);
        _ = editor;
    }

    [Fact]
    public async Task Leave_WorksForAMember_ButNotForTheOnlyOwner()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var (member, _) = await Api.AddMemberAsync(owner, accountId, PermissionType.Editor);

        (await member.PostAsync($"v1/account/{accountId}/leave", null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await owner.PostAsync($"v1/account/{accountId}/leave", null, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await HistoryAsync(owner, accountId, "&kind=members")).Items.Should().Contain(i => i.Action == "left");
    }

    [Fact]
    public async Task Delete_ByTheOwner_HidesTheAccountFromEveryMember()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var (editor, _) = await Api.AddMemberAsync(owner, accountId, PermissionType.Editor);

        (await editor.DeleteAsync($"v1/account/{accountId}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await owner.DeleteAsync($"v1/account/{accountId}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await owner.GetAsync($"v1/account/{accountId}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await editor.GetAsync($"v1/account/{accountId}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.GetStringAsync("v1/account", TestContext.Current.CancellationToken)).Should().NotContain(accountId.ToString());
        (await editor.GetStringAsync("v1/account", TestContext.Current.CancellationToken)).Should().NotContain(accountId.ToString());
    }

    [Fact]
    public async Task NewAccount_KeepsTheDescription()
    {
        var (_, owner, _) = await Api.CreateBudgetAsync();
        var currency = Andor.Shared.Lookups.Currency.GetByISO("BRL").Id.ToString();

        var created = await ReadAsync<AccountOutput>(await owner.PostAsJsonAsync("v1/Account",
            new Andor.Accounts.Contracts.AccountInput("Praia", currency, "Casa de praia"), ComponentTestJson.Options, TestContext.Current.CancellationToken));

        created.Description.Should().Be("Casa de praia");
    }
}
