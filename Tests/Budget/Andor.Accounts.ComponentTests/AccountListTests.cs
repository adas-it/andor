using System.Net.Http.Json;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Invites;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>GET v1/account: the accounts of the logged user only, paged and counted over those, with the output fields intact.</summary>
public sealed class AccountListTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, BudgetVsActualTests.Unlimited());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<PaginatedListOutput<AccountOutput>> ListAsync(HttpClient client, string query = "")
    {
        var response = await client.GetAsync("v1/account" + query, Token);
        return await ReadAsync<PaginatedListOutput<AccountOutput>>(response);
    }

    [Fact]
    public async Task List_DoesNotShowTheAccountsOfOthers_AndCountsOnlyTheUsersOwn()
    {
        var (mine, owner, _) = await Api.CreateBudgetAsync();
        _ = await Api.CreateBudgetAsync();
        _ = await Api.CreateBudgetAsync();

        var list = await ListAsync(owner);

        list.Total.Should().Be(1);
        list.Items.Should().ContainSingle().Which.Id.Should().Be(mine.ToString());
    }

    [Fact]
    public async Task List_PagesOverTheUsersAccounts_NotOverEveryAccount()
    {
        var (first, owner, _) = await Api.CreateBudgetAsync();
        // five other users' accounts are created before the user joins two more
        for (var i = 0; i < 5; i++)
        {
            _ = await Api.CreateBudgetAsync();
        }

        var second = (await ReadAsync<AccountOutput>(await owner.PostAsJsonAsync("v1/account",
            new Andor.Accounts.Contracts.AccountInput("Second", (await ListAsync(owner)).Items[0].Currency.Id), ComponentTestJson.Options, Token)));

        var firstPage = await ListAsync(owner, "?page=0&per_page=1");
        var secondPage = await ListAsync(owner, "?page=1&per_page=1");

        firstPage.Total.Should().Be(2);
        secondPage.Total.Should().Be(2);
        firstPage.Items.Should().ContainSingle();
        secondPage.Items.Should().ContainSingle();
        new[] { firstPage.Items[0].Id, secondPage.Items[0].Id }.Should().BeEquivalentTo(new[] { first.ToString(), second.Id });
    }

    [Fact]
    public async Task List_FiltersBySearch()
    {
        var (_, owner, _) = await Api.CreateBudgetAsync();

        (await ListAsync(owner, "?search=fam")).Items.Should().ContainSingle();
        (await ListAsync(owner, "?search=zzz")).Items.Should().BeEmpty();
    }

    [Fact]
    public async Task List_KeepsTheFieldsOfTheAccountOutput()
    {
        var (accountId, owner, user) = await Api.CreateBudgetAsync("EUR");
        var (editor, editorUser) = await Api.AddMemberAsync(owner, accountId, PermissionType.Editor);
        var pending = Guid.NewGuid();
        (await owner.PostAsJsonAsync($"v1/account/{accountId}/invites", new InviteInput(null, pending, PermissionType.Viewer.Key),
            ComponentTestJson.Options, Token)).EnsureSuccessStatusCode();
        var food = await CreateCategoryAsync(owner, accountId, "Food");
        var market = await CreateSubCategoryAsync(owner, accountId, food.Id, "Market");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Debit", Kind = 2 });
        var early = new DateTime(2025, 2, 10, 12, 0, 0, DateTimeKind.Utc);
        var late = new DateTime(2025, 9, 20, 12, 0, 0, DateTimeKind.Utc);
        (await AddMovementAsync(owner, accountId, market.Id, debit.Id, 10, late)).EnsureSuccessStatusCode();
        (await AddMovementAsync(owner, accountId, market.Id, debit.Id, 20, early)).EnsureSuccessStatusCode();
        (await owner.PutAsJsonAsync($"v1/account/{accountId}/start-month",
            new Andor.Accounts.Contracts.Accounts.Requests.AccountStartMonthInput(2025, 3), ComponentTestJson.Options, Token)).EnsureSuccessStatusCode();

        var asOwner = (await ListAsync(owner)).Items.Single();
        var asEditor = (await ListAsync(editor)).Items.Single();

        asOwner.Id.Should().Be(accountId.ToString());
        asOwner.Name.Should().Be("Family");
        asOwner.Currency.Iso.Should().Be("EUR");
        asOwner.Deleted.Should().BeFalse();
        asOwner.MemberCount.Should().Be(2);
        asOwner.PendingInvites.Should().Be(1);
        asOwner.Participants.Select(p => p.Id).Should().BeEquivalentTo([user.Id.ToString(), editorUser.Id.ToString()]);
        asOwner.MyRole.Should().Be(PermissionType.Owner.Key);
        asOwner.IsBillingOwner.Should().BeTrue();
        asOwner.BillingOwnerUserId.Should().Be(user.Id.ToString());
        asOwner.StartMonth.Should().Be(new AccountStartMonthOutput(2025, 3));
        asOwner.FirstMovement.Should().Be(early);
        asOwner.LastMovement.Should().Be(late);

        asEditor.MyRole.Should().Be(PermissionType.Editor.Key);
        asEditor.IsBillingOwner.Should().BeFalse();
        asEditor.MemberCount.Should().Be(2);
    }

    [Fact]
    public async Task List_OfAnAccountWithoutMovements_HasNoFirstOrLastMovement()
    {
        var (_, owner, _) = await Api.CreateBudgetAsync();

        var item = (await ListAsync(owner)).Items.Single();

        item.FirstMovement.Should().BeNull();
        item.LastMovement.Should().BeNull();
    }
}
