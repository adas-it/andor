using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Contracts.Categories;
using Andor.Accounts.Contracts.Invites;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Contracts.SubCategories;
using Andor.Accounts.Contracts.SubCategories.Responses;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Features = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Features;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;

namespace Andor.Accounts.ComponentTests;

/// <summary>GET/PUT v1/account/{id}/budget/{year} and the inline subcategory creation of the budget screen.</summary>
public sealed class AccountBudgetControllerTests : IAsyncLifetime
{
    private static readonly int Year = DateTime.UtcNow.Year;
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync()
        => await _factory.PublishPlansAsync(1, new PlanSnapshotInput("free", "Free", true,
            new Dictionary<string, bool>
            {
                [Features.ReportsExport] = false,
                [Features.ReportsAdvanced] = false,
                [Features.BankingAutoImport] = false,
                [Features.SupportPriority] = false,
            },
            new Dictionary<string, long?>
            {
                [Limits.BudgetsMax] = 3,
                [Limits.MembersMax] = 5,
                [Limits.CustomCategoriesMax] = 10,
                [Limits.MonthlyTransactionsMax] = null,
                [Limits.HistoryMonths] = 12,
                [Limits.AttachmentsStorageMb] = 50,
            }));

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Get_WithoutASavedBudget_ReturnsVersionZeroAndNoLines()
    {
        var (accountId, owner) = await CreateBudgetAsync();

        var budget = await ReadAsync<AnnualBudgetOutput>(await owner.GetAsync($"v1/account/{accountId}/budget/{Year}", TestContext.Current.CancellationToken));

        budget.Version.Should().Be(0);
        budget.Year.Should().Be(Year);
        budget.Lines.Should().BeEmpty();
        budget.Currency!.Iso.Should().Be("BRL");
    }

    [Fact]
    public async Task Put_ThenGet_ReturnsTheSavedLines()
    {
        var (accountId, owner) = await CreateBudgetAsync();
        var rent = await CreateSubCategoryAsync(owner, accountId, "Moradia", "Aluguel");

        var saved = await ReadAsync<AnnualBudgetOutput>(await SaveAsync(owner, accountId, 0, Line(rent, 437.5m)));
        var loaded = await ReadAsync<AnnualBudgetOutput>(await owner.GetAsync($"v1/account/{accountId}/budget/{Year}", TestContext.Current.CancellationToken));

        saved.Version.Should().Be(1);
        loaded.Version.Should().Be(1);
        loaded.UpdatedAt.Should().NotBeNull();
        var line = loaded.Lines.Should().ContainSingle().Subject;
        line.SubCategoryId.Should().Be(rent.ToString());
        line.Amounts.Should().HaveCount(12).And.AllBeEquivalentTo(437.5m);
        line.Deleted.Should().BeFalse();
    }

    [Fact]
    public async Task Put_TwiceWithTheSameVersion_OnlyTheFirstPasses()
    {
        var (accountId, owner) = await CreateBudgetAsync();
        var rent = await CreateSubCategoryAsync(owner, accountId, "Moradia", "Aluguel");

        var first = await SaveAsync(owner, accountId, 0, Line(rent, 100));
        var second = await SaveAsync(owner, accountId, 0, Line(rent, 200));

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(second)).Should().Be(16_021);
        var loaded = await ReadAsync<AnnualBudgetOutput>(await owner.GetAsync($"v1/account/{accountId}/budget/{Year}", TestContext.Current.CancellationToken));
        loaded.Lines.Single().Amounts[0].Should().Be(100);
    }

    [Fact]
    public async Task Put_SecondSave_ReplacesTheYear()
    {
        var (accountId, owner) = await CreateBudgetAsync();
        var rent = await CreateSubCategoryAsync(owner, accountId, "Moradia", "Aluguel");
        var food = await CreateSubCategoryAsync(owner, accountId, "Alimentação", "Supermercado");
        _ = await ReadAsync<AnnualBudgetOutput>(await SaveAsync(owner, accountId, 0, Line(rent, 100), Line(food, 50)));

        var saved = await ReadAsync<AnnualBudgetOutput>(await SaveAsync(owner, accountId, 1, Line(food, 60)));

        saved.Version.Should().Be(2);
        saved.Lines.Should().ContainSingle().Which.SubCategoryId.Should().Be(food.ToString());
    }

    [Fact]
    public async Task Put_WithASubCategoryOfAnotherAccount_IsBadRequest()
    {
        var (accountId, owner) = await CreateBudgetAsync();
        var (otherId, other) = await CreateBudgetAsync();
        var foreign = await CreateSubCategoryAsync(other, otherId, "Lazer", "Cinema");

        var response = await SaveAsync(owner, accountId, 0, Line(foreign, 10));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be(16_022);
    }

    [Fact]
    public async Task Put_WithThreeDecimalPlaces_IsBadRequest()
    {
        var (accountId, owner) = await CreateBudgetAsync();
        var rent = await CreateSubCategoryAsync(owner, accountId, "Moradia", "Aluguel");

        var response = await SaveAsync(owner, accountId, 0, Line(rent, 1.005m));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be(16_024);
    }

    [Fact]
    public async Task Get_YearOutOfRange_IsBadRequest()
    {
        var (accountId, owner) = await CreateBudgetAsync();

        var response = await owner.GetAsync($"v1/account/{accountId}/budget/{Year + 6}", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be(16_025);
    }

    [Fact]
    public async Task Viewer_CanReadButNotSave()
    {
        var (accountId, owner) = await CreateBudgetAsync();
        var rent = await CreateSubCategoryAsync(owner, accountId, "Moradia", "Aluguel");
        var viewer = await AddMemberAsync(owner, accountId, PermissionType.Viewer);

        (await viewer.GetAsync($"v1/account/{accountId}/budget/{Year}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SaveAsync(viewer, accountId, 0, Line(rent, 10))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Editor_CanSave()
    {
        var (accountId, owner) = await CreateBudgetAsync();
        var rent = await CreateSubCategoryAsync(owner, accountId, "Moradia", "Aluguel");
        var editor = await AddMemberAsync(owner, accountId, PermissionType.Editor);

        (await SaveAsync(editor, accountId, 0, Line(rent, 10))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task MemberOfAnotherAccount_CannotReadOrSave()
    {
        var (accountId, owner) = await CreateBudgetAsync();
        var rent = await CreateSubCategoryAsync(owner, accountId, "Moradia", "Aluguel");
        var (_, outsider) = await CreateBudgetAsync();

        (await outsider.GetAsync($"v1/account/{accountId}/budget/{Year}", TestContext.Current.CancellationToken)).StatusCode
            .Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
        (await SaveAsync(outsider, accountId, 0, Line(rent, 10))).StatusCode
            .Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task DeletedSubCategory_StaysAsAReadOnlyLineUntilLeftOut()
    {
        var (accountId, owner) = await CreateBudgetAsync();
        var rent = await CreateSubCategoryAsync(owner, accountId, "Moradia", "Aluguel");
        var food = await CreateSubCategoryAsync(owner, accountId, "Alimentação", "Supermercado");
        _ = await ReadAsync<AnnualBudgetOutput>(await SaveAsync(owner, accountId, 0, Line(rent, 437), Line(food, 50)));
        await SoftDeleteSubCategoryAsync(rent);

        var loaded = await ReadAsync<AnnualBudgetOutput>(await owner.GetAsync($"v1/account/{accountId}/budget/{Year}", TestContext.Current.CancellationToken));
        var deleted = loaded.Lines.Single(x => x.SubCategoryId == rent.ToString());
        deleted.Deleted.Should().BeTrue();
        deleted.Name.Should().Be("Aluguel");
        deleted.CategoryId.Should().NotBeNullOrEmpty();

        // Sent back unchanged it stays; changed it is rejected; left out it goes away.
        (await SaveAsync(owner, accountId, 1, Line(rent, 437), Line(food, 60))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SaveAsync(owner, accountId, 2, Line(rent, 500), Line(food, 60))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var cleared = await ReadAsync<AnnualBudgetOutput>(await SaveAsync(owner, accountId, 2, Line(food, 60)));
        cleared.Lines.Should().ContainSingle().Which.SubCategoryId.Should().Be(food.ToString());
    }

    [Fact]
    public async Task CreateSubCategory_WithoutDescription_ReturnsItsId()
    {
        var (accountId, owner) = await CreateBudgetAsync();
        var categoryId = await CreateCategoryAsync(owner, accountId, "Moradia");

        var response = await owner.PostAsJsonAsync($"v1/account/{accountId}/sub-category",
            new CreateSubCategoryInput { Name = "Aluguel", CategoryId = categoryId }, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        var created = await ReadAsync<SubCategoryOutput>(response);
        created.Id.Should().NotBeNullOrEmpty();
        created.Name.Should().Be("Aluguel");
        created.Category.Id.Should().Be(categoryId.ToString());
    }

    [Fact]
    public async Task CreateSubCategory_WithARepeatedName_IsBadRequest()
    {
        var (accountId, owner) = await CreateBudgetAsync();
        var categoryId = await CreateCategoryAsync(owner, accountId, "Moradia");
        var input = new CreateSubCategoryInput { Name = "Aluguel", CategoryId = categoryId };
        (await owner.PostAsJsonAsync($"v1/account/{accountId}/sub-category", input, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();

        var again = await owner.PostAsJsonAsync($"v1/account/{accountId}/sub-category",
            input with { Name = "aluguel" }, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(again)).Should().Be(16_020);
    }

    private static AnnualBudgetLineInput Line(Guid subCategoryId, decimal everyMonth)
        => new(subCategoryId, Enumerable.Repeat(everyMonth, 12).ToArray());

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, Guid accountId, int version,
        params AnnualBudgetLineInput[] lines)
        => client.PutAsJsonAsync($"v1/account/{accountId}/budget/{Year}",
            new SaveAnnualBudgetInput { Version = version, Lines = [.. lines] }, ComponentTestJson.Options);

    private async Task<(Guid AccountId, HttpClient Owner)> CreateBudgetAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var currency = await scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>()
            .GetByIsoAsync("BRL", CancellationToken.None);

        var client = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Users"));
        var created = await ReadAsync<AccountOutput>(await client.PostAsJsonAsync("v1/Account",
            new AccountInput("Family", currency!.Id.ToString()), ComponentTestJson.Options));
        return (Guid.Parse(created.Id), client);
    }

    private static async Task<Guid> CreateCategoryAsync(HttpClient client, Guid accountId, string name)
    {
        (await client.PostAsJsonAsync($"v1/account/{accountId}/category",
            new CreateCategoryInput { Name = name, Description = name, TypeId = MovementType.MoneySpending.Key },
            ComponentTestJson.Options)).EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(await client.GetStringAsync($"v1/account/{accountId}/category?per_page=100"));
        return document.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
            .Where(x => x.GetProperty("name").GetString() == name)
            .Select(x => Guid.Parse(x.GetProperty("id").GetString()!))
            .First();
    }

    private static async Task<Guid> CreateSubCategoryAsync(HttpClient client, Guid accountId, string category, string name)
    {
        var categoryId = await CreateCategoryAsync(client, accountId, category);
        var created = await ReadAsync<SubCategoryOutput>(await client.PostAsJsonAsync($"v1/account/{accountId}/sub-category",
            new CreateSubCategoryInput { Name = name, CategoryId = categoryId }, ComponentTestJson.Options));
        return Guid.Parse(created.Id);
    }

    /// <summary>There is no delete endpoint yet (BACKEND-PENDINGS): soft-delete straight in the database.</summary>
    private async Task SoftDeleteSubCategoryAsync(Guid id)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<Andor.Accounts.Infrastructure.Context.AccountsContext>();
        var subCategory = await context.Set<Andor.Accounts.Domain.SubCategories.SubCategory>()
            .FirstAsync(x => x.Id == Andor.Accounts.Domain.SubCategories.ValueObjects.SubCategoryId.Load(id));
        _ = subCategory.SoftDelete();
        _ = await context.SaveChangesAsync();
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
}
