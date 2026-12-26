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
using Andor.Accounts.Domain.BudgetAreas;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Features = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Features;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;

namespace Andor.Accounts.ComponentTests;

/// <summary>GET/PUT/POST reset v1/account/{id}/budget-areas (spec metas-por-area).</summary>
public sealed class AccountBudgetAreasControllerTests : IAsyncLifetime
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
    public async Task Get_WithoutSavedAreas_ReturnsFourDefaultAreasAndLinksNewSubCategoriesToDefault()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var customSub = await CreateSubCategoryAsync(owner, accountId, "Moradia", "Aluguel", MovementType.MoneySpending);

        var output = await ReadAsync<BudgetAreasOutput>(
            await owner.GetAsync($"v1/account/{accountId}/budget-areas?year={Year}", TestContext.Current.CancellationToken));

        output.Year.Should().Be(Year);
        output.IsCustomized.Should().BeFalse();
        output.Areas.Should().HaveCount(4);
        output.Areas.Select(a => a.Percent).Should().Equal(30m, 5m, 10m, 55m);
        output.Areas.Single(a => a.IsSavings).Name.Should().Be(DefaultBudgetAreas.InvestmentsName);
        var defaultArea = output.Areas.Single(a => a.IsDefault);
        defaultArea.Name.Should().Be(DefaultBudgetAreas.DayToDayName);
        defaultArea.SubCategoryIds.Should().Contain(customSub.ToString());
    }

    [Fact]
    public async Task Put_WithSum95_ReturnsBadRequest16026()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var input = new SaveBudgetAreasInput
        {
            Areas =
            [
                new(null, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, []),
                new(null, "Dia a dia", "#1E88E5", 65, IsDefault: true, IsSavings: false, []),
            ]
        };

        var response = await owner.PutAsJsonAsync($"v1/account/{accountId}/budget-areas?year={Year}", input,
            ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be(16_026);
    }

    [Fact]
    public async Task Put_WithDuplicateSubCategory_ReturnsBadRequest16027()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var sub = await CreateSubCategoryAsync(owner, accountId, "Lazer", "Cinema", MovementType.MoneySpending);
        var input = new SaveBudgetAreasInput
        {
            Areas =
            [
                new(null, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [sub]),
                new(null, "Educação", "#7E57C2", 10, IsDefault: false, IsSavings: false, [sub]),
                new(null, "Dia a dia", "#1E88E5", 60, IsDefault: true, IsSavings: false, []),
            ]
        };

        var response = await owner.PutAsJsonAsync($"v1/account/{accountId}/budget-areas?year={Year}", input,
            ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be(16_027);
    }

    [Fact]
    public async Task Put_RemovingAreaMovesSubCategoriesToDefault_AndRemovingDefaultReturns400()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var subA = await CreateSubCategoryAsync(owner, accountId, "Invest", "Ações", MovementType.MoneySpending);
        var subB = await CreateSubCategoryAsync(owner, accountId, "Cursos", "Inglês", MovementType.MoneySpending);

        var saved = await ReadAsync<BudgetAreasOutput>(await owner.PutAsJsonAsync($"v1/account/{accountId}/budget-areas?year={Year}",
            new SaveBudgetAreasInput
            {
                Areas =
                [
                    new(null, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [subA]),
                    new(null, "Educação", "#7E57C2", 10, IsDefault: false, IsSavings: false, [subB]),
                    new(null, "Dia a dia", "#1E88E5", 60, IsDefault: true, IsSavings: false, []),
                ]
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken));

        saved.IsCustomized.Should().BeTrue();
        var invId = Guid.Parse(saved.Areas[0].Id);
        var defaultId = Guid.Parse(saved.Areas.Single(a => a.IsDefault).Id);

        // Remove Educação -> subB returns to Dia a dia
        var withoutEdu = await ReadAsync<BudgetAreasOutput>(await owner.PutAsJsonAsync($"v1/account/{accountId}/budget-areas?year={Year}",
            new SaveBudgetAreasInput
            {
                Areas =
                [
                    new(invId, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [subA]),
                    new(defaultId, "Dia a dia", "#1E88E5", 70, IsDefault: true, IsSavings: false, []),
                ]
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken));

        withoutEdu.Areas.Should().HaveCount(2);
        withoutEdu.Areas.Single(a => a.IsDefault).SubCategoryIds.Should().Contain(subB.ToString());

        // Attempt to remove Dia a dia -> 400 (16028)
        var removeDefault = await owner.PutAsJsonAsync($"v1/account/{accountId}/budget-areas?year={Year}",
            new SaveBudgetAreasInput
            {
                Areas =
                [
                    new(invId, "Investimentos", "#00796B", 100, IsDefault: true, IsSavings: true, [subA]),
                ]
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        removeDefault.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(removeDefault)).Should().Be(16_028);

        // Reset restores defaults
        var reset = await ReadAsync<BudgetAreasOutput>(
            await owner.PostAsync($"v1/account/{accountId}/budget-areas/reset?year={Year}", null, TestContext.Current.CancellationToken));
        reset.IsCustomized.Should().BeFalse();
        reset.Areas.Should().HaveCount(4);
    }

    [Fact]
    public async Task Totals_MatchBudgetVsActual()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var salary = await CreateSubCategoryAsync(owner, accountId, "Receitas", "Salário", MovementType.MoneyDeposit);
        var inv = await CreateSubCategoryAsync(owner, accountId, "Invest", "Tesouro", MovementType.MoneySpending);
        var rent = await CreateSubCategoryAsync(owner, accountId, "Moradia", "Aluguel", MovementType.MoneySpending);

        var budgetInput = new SaveAnnualBudgetInput
        {
            Version = 0,
            Lines =
            [
                new(salary, Enumerable.Repeat(1000m, 12).ToArray()),
                new(inv, Enumerable.Repeat(300m, 12).ToArray()),
                new(rent, Enumerable.Repeat(500m, 12).ToArray()),
            ]
        };
        (await owner.PutAsJsonAsync($"v1/account/{accountId}/budget/{Year}", budgetInput, ComponentTestJson.Options,
            TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var saved = await ReadAsync<BudgetAreasOutput>(await owner.PutAsJsonAsync($"v1/account/{accountId}/budget-areas?year={Year}",
            new SaveBudgetAreasInput
            {
                Areas =
                [
                    new(null, "Investimentos", "#00796B", 30, IsDefault: false, IsSavings: true, [inv]),
                    new(null, "Dia a dia", "#1E88E5", 70, IsDefault: true, IsSavings: false, []),
                ]
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken));

        var vsActual = await ReadAsync<BudgetVsActualOutput>(
            await owner.GetAsync($"v1/account/{accountId}/budget/{Year}/vs-actual", TestContext.Current.CancellationToken));

        var expectedIncome = vsActual.Sections.Where(s => s.Type == "income")
            .SelectMany(s => s.Categories).SelectMany(c => c.SubCategories)
            .Sum(sc => sc.Planned.Sum(p => p ?? 0m));
        var expectedExpense = vsActual.Sections.Where(s => s.Type == "expense")
            .SelectMany(s => s.Categories).SelectMany(c => c.SubCategories)
            .Sum(sc => sc.Planned.Sum(p => p ?? 0m));

        saved.PlannedIncome.Should().Be(expectedIncome);
        saved.Areas.Sum(a => a.PlannedAmount).Should().Be(expectedExpense);
        saved.Areas.Single(a => a.IsSavings).PlannedAmount.Should().Be(300m * (12 - vsActual.LockedMonths.Count));
        saved.Areas.Single(a => a.IsDefault).PlannedAmount.Should().Be(500m * (12 - vsActual.LockedMonths.Count));
    }

    [Fact]
    public async Task Put_WithDeductions_TakesThemFromTheIncomeAndFromTheAreas()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var salary = await CreateSubCategoryAsync(owner, accountId, "Receitas", "Salário", MovementType.MoneyDeposit);
        var rent = await CreateSubCategoryAsync(owner, accountId, "Moradia", "Aluguel", MovementType.MoneySpending);
        var union = await CreateSubCategoryAsync(owner, accountId, "Trabalho", "Sindicato", MovementType.MoneySpending);

        var budgetInput = new SaveAnnualBudgetInput
        {
            Version = 0,
            Lines =
            [
                new(salary, Enumerable.Repeat(1000m, 12).ToArray()),
                new(rent, Enumerable.Repeat(500m, 12).ToArray()),
                new(union, Enumerable.Repeat(200m, 12).ToArray()),
            ]
        };
        (await owner.PutAsJsonAsync($"v1/account/{accountId}/budget/{Year}", budgetInput, ComponentTestJson.Options,
            TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        (await owner.PutAsJsonAsync($"v1/account/{accountId}/budget-areas?year={Year}", new SaveBudgetAreasInput
        {
            Areas = [new(null, "Dia a dia", "#1E88E5", 100, IsDefault: true, IsSavings: false, [])],
            DeductionSubCategoryIds = [union]
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        // Read back from the database: the deductions are stored, and are not one of the areas.
        var output = await ReadAsync<BudgetAreasOutput>(
            await owner.GetAsync($"v1/account/{accountId}/budget-areas?year={Year}", TestContext.Current.CancellationToken));

        output.Areas.Should().ContainSingle();
        output.PlannedIncome.Should().BePositive();
        output.PlannedDeductions.Should().Be(output.PlannedIncome * 0.2m);
        output.Areas.Sum(a => a.PlannedAmount).Should().Be(output.PlannedIncome * 0.5m);
        output.DeductionSubCategoryIds.Should().Equal(union.ToString());
        output.Areas.SelectMany(a => a.SubCategoryIds).Should().NotContain(union.ToString());

        // Saving again without saying the deductions keeps them.
        var again = await ReadAsync<BudgetAreasOutput>(await owner.PutAsJsonAsync($"v1/account/{accountId}/budget-areas?year={Year}",
            new SaveBudgetAreasInput
            {
                Areas = [new(Guid.Parse(output.Areas[0].Id), "Dia a dia", "#1E88E5", 100, IsDefault: true, IsSavings: false, [])]
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken));
        again.DeductionSubCategoryIds.Should().Equal(union.ToString());
    }

    [Fact]
    public async Task Viewer_CanGetButCannotSaveOrReset()
    {
        var (accountId, owner) = await CreateAccountAsync();
        var viewer = await AddMemberAsync(owner, accountId, PermissionType.Viewer);

        var getResponse = await viewer.GetAsync($"v1/account/{accountId}/budget-areas?year={Year}", TestContext.Current.CancellationToken);
        getResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var putResponse = await viewer.PutAsJsonAsync($"v1/account/{accountId}/budget-areas?year={Year}",
            new SaveBudgetAreasInput { Areas = [new(null, "Dia a dia", "#1E88E5", 100, IsDefault: true, IsSavings: false, [])] },
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        putResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var resetResponse = await viewer.PostAsync($"v1/account/{accountId}/budget-areas/reset?year={Year}", null,
            TestContext.Current.CancellationToken);
        resetResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private async Task<(Guid AccountId, HttpClient Owner)> CreateAccountAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var currency = await scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>()
            .GetByIsoAsync("BRL", CancellationToken.None);

        var client = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Users"));
        var created = await ReadAsync<AccountOutput>(await client.PostAsJsonAsync("v1/Account",
            new AccountInput("Family", currency!.Id.ToString()), ComponentTestJson.Options));
        return (Guid.Parse(created.Id), client);
    }

    private static async Task<Guid> CreateCategoryAsync(HttpClient client, Guid accountId, string name, MovementType type)
    {
        (await client.PostAsJsonAsync($"v1/account/{accountId}/category",
            new CreateCategoryInput { Name = name, Description = name, TypeId = type.Key },
            ComponentTestJson.Options)).EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(await client.GetStringAsync($"v1/account/{accountId}/category?per_page=100"));
        return document.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
            .Where(x => x.GetProperty("name").GetString() == name)
            .Select(x => Guid.Parse(x.GetProperty("id").GetString()!))
            .First();
    }

    private static async Task<Guid> CreateSubCategoryAsync(HttpClient client, Guid accountId, string category, string name, MovementType type)
    {
        var categoryId = await CreateCategoryAsync(client, accountId, category, type);
        var created = await ReadAsync<SubCategoryOutput>(await client.PostAsJsonAsync($"v1/account/{accountId}/sub-category",
            new CreateSubCategoryInput { Name = name, CategoryId = categoryId }, ComponentTestJson.Options));
        return Guid.Parse(created.Id);
    }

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
