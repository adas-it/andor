using System.Net.Http.Json;
using Andor.Accounts.Contracts.Categories.Response;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Contracts.SubCategories.Responses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>The lists and details of categories, sub-categories and payment methods: search, filters, order and paging.</summary>
public sealed class ClassificationQueriesTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, CategoryOutput Food, CategoryOutput Salary, SubCategoryOutput Market,
        SubCategoryOutput Bakery, SubCategoryOutput Pay, PaymentMethodOutput Debit, PaymentMethodOutput Card);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var food = await CreateCategoryAsync(owner, accountId, "Alimentação");
        var salary = await CreateCategoryAsync(owner, accountId, "Renda", MovementType.MoneyDeposit);
        var market = await CreateSubCategoryAsync(owner, accountId, food.Id, "Mercado");
        var bakery = await CreateSubCategoryAsync(owner, accountId, food.Id, "Padaria");
        var pay = await CreateSubCategoryAsync(owner, accountId, salary.Id, "Salário");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Nubank", Kind = 3, ClosingDay = 10, DueDay = 20 });
        return new Budget(accountId, owner, food, salary, market, bakery, pay, debit, card);
    }

    private static Task<List<T>> ItemsAsync<T>(Budget b, string path, string query = "")
        => ListAsync<T>(b.Owner, $"v1/account/{b.AccountId}/{path}{query}");

    private static async Task<(int Status, int Code)> FailureAsync(HttpResponseMessage response)
    {
        var (code, _) = await ErrorAsync(response);
        return ((int)response.StatusCode, code);
    }

    [Fact]
    public async Task Categories_CanBeSearchedByNameAndFilteredByType()
    {
        var b = await CreateAsync();

        var bySearch = await ItemsAsync<CategoryOutput>(b, "category", "?search=alim");
        var incomes = await ItemsAsync<CategoryOutput>(b, "category", $"?type={MovementType.MoneyDeposit.Key}");

        bySearch.Select(c => c.Name).Should().Equal("Alimentação");
        incomes.Select(c => c.Name).Should().Equal("Renda");
    }

    [Fact]
    public async Task Categories_CanBeOrderedDescendingAndPaged()
    {
        var b = await CreateAsync();

        var all = await ItemsAsync<CategoryOutput>(b, "category", "?dir=Desc&per_page=100");
        var firstPage = await ItemsAsync<CategoryOutput>(b, "category", "?per_page=1&page=0");
        var secondPage = await ItemsAsync<CategoryOutput>(b, "category", "?per_page=1&page=1");

        all.Select(c => c.Name).Should().BeInDescendingOrder();
        firstPage.Should().HaveCount(1);
        secondPage.Should().HaveCount(1);
        secondPage[0].Id.Should().NotBe(firstPage[0].Id);
    }

    [Fact]
    public async Task ACategory_IsReadById_WithItsSubCategoryCount_AndAnUnknownOneIsNotFound()
    {
        var b = await CreateAsync();

        var food = await ReadAsync<CategoryOutput>(await b.Owner.GetAsync($"v1/account/{b.AccountId}/category/{b.Food.Id}", TestContext.Current.CancellationToken));
        var missing = await b.Owner.GetAsync($"v1/account/{b.AccountId}/category/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        food.Name.Should().Be("Alimentação");
        food.SubCategoryCount.Should().Be(2);
        (await FailureAsync(missing)).Code.Should().Be(12225);
    }

    [Fact]
    public async Task SubCategories_CanBeFilteredByCategory_SearchedAndOrdered()
    {
        var b = await CreateAsync();

        var ofFood = await ItemsAsync<SubCategoryOutput>(b, "sub-category", $"?category={b.Food.Id}&per_page=100");
        var bySearch = await ItemsAsync<SubCategoryOutput>(b, "sub-category", "?search=padar");
        var descending = await ItemsAsync<SubCategoryOutput>(b, "sub-category", "?dir=Desc&per_page=100");

        ofFood.Select(s => s.Name).Should().Equal("Mercado", "Padaria");
        bySearch.Select(s => s.Name).Should().Equal("Padaria");
        descending.Select(s => s.Name).Should().BeInDescendingOrder();
        descending.Should().HaveCount(3);
    }

    [Fact]
    public async Task ASubCategory_IsReadById_AndAnUnknownOneIsNotFound()
    {
        var b = await CreateAsync();

        var market = await ReadAsync<SubCategoryOutput>(await b.Owner.GetAsync($"v1/account/{b.AccountId}/sub-category/{b.Market.Id}", TestContext.Current.CancellationToken));
        var missing = await b.Owner.GetAsync($"v1/account/{b.AccountId}/sub-category/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        market.Name.Should().Be("Mercado");
        market.Category.Id.Should().Be(b.Food.Id);
        (await FailureAsync(missing)).Code.Should().Be(12223);
    }

    [Fact]
    public async Task PaymentMethods_CanBeFilteredByKind_AndSearched()
    {
        var b = await CreateAsync();

        var cards = await ItemsAsync<PaymentMethodOutput>(b, "payment-method", "?kind=3");
        var bySearch = await ItemsAsync<PaymentMethodOutput>(b, "payment-method", "?search=déb");

        cards.Select(p => p.Name).Should().Equal("Nubank");
        bySearch.Select(p => p.Name).Should().Equal("Débito");
    }

    [Fact]
    public async Task PaymentMethods_HideTheDeactivatedOnesUnlessAsked_AndOrderDescending()
    {
        var b = await CreateAsync();
        (await b.Owner.PatchAsJsonAsync($"v1/account/{b.AccountId}/payment-method/{b.Debit.Id}/active", new SetPaymentMethodActiveInput(false),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var active = await ItemsAsync<PaymentMethodOutput>(b, "payment-method", "?per_page=100");
        var everything = await ItemsAsync<PaymentMethodOutput>(b, "payment-method", "?includeInactive=true&dir=Desc&per_page=100");

        active.Select(p => p.Name).Should().NotContain("Débito");
        everything.Select(p => p.Name).Should().Contain("Débito");
        everything.Single(p => p.Name == "Débito").IsActive.Should().BeFalse();
        everything.Select(p => p.Name).Should().BeInDescendingOrder();
    }

    [Fact]
    public async Task APaymentMethod_IsReadById_WithItsUsage_AndAnUnknownOneIsNotFound()
    {
        var b = await CreateAsync();

        var card = await ReadAsync<PaymentMethodOutput>(await b.Owner.GetAsync($"v1/account/{b.AccountId}/payment-method/{b.Card.Id}", TestContext.Current.CancellationToken));
        var missing = await b.Owner.GetAsync($"v1/account/{b.AccountId}/payment-method/{Guid.NewGuid()}", TestContext.Current.CancellationToken);

        card.Name.Should().Be("Nubank");
        card.ClosingDay.Should().Be(10);
        card.UsageCount.Should().Be(0);
        (await FailureAsync(missing)).Code.Should().Be(12227);
    }
}
