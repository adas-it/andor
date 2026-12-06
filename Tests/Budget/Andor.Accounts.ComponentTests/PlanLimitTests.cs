using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Categories;
using Andor.Accounts.Contracts.Entitlements;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.Domain.MovementTypes;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Features = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Features;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// Quantitative plan limits where resources are created (ADR-0010, phase 3): budgets per billing owner, custom
/// categories per budget; 400 with code 16004 when the plan does not allow one more. Each test has its own factory.
/// </summary>
public sealed class PlanLimitTests : IAsyncLifetime
{
    private static readonly PlanSnapshotInput Free = Plan("free", isDefault: true, budgets: 2, categories: 1);
    private static readonly PlanSnapshotInput Plus = Plan("plus", isDefault: false, budgets: null, categories: null);

    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, Free, Plus);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Budgets_AreLimitedPerBillingOwner_AndAnUpgradeAllowsMore()
    {
        var (user, client) = NewUser();

        (await CreateBudgetAsync(client)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await CreateBudgetAsync(client)).StatusCode.Should().Be(HttpStatusCode.OK);
        var third = await CreateBudgetAsync(client);

        await _factory.PublishSubscriptionAsync(user.Id, "plus", "Active");
        var afterUpgrade = await CreateBudgetAsync(client);

        third.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(third)).Should().Be(16_004);
        afterUpgrade.StatusCode.Should().Be(HttpStatusCode.OK, "Plus has no budget limit");
    }

    [Fact]
    public async Task Budgets_OfOtherOwners_DoNotCount()
    {
        var (_, first) = NewUser();
        var (_, second) = NewUser();

        _ = await CreateBudgetAsync(first);
        _ = await CreateBudgetAsync(first);

        (await CreateBudgetAsync(second)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Budgets_CreatedConcurrently_NeverExceedTheLimit()
    {
        var (user, client) = NewUser();

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => CreateBudgetAsync(client)));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().BeInRange(1, 2);
        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK || r.StatusCode == HttpStatusCode.BadRequest);
        (await ListBudgetsAsync(client, user)).Should().BeLessThanOrEqualTo(2);
    }

    [Fact]
    public async Task CustomCategories_AreLimitedPerBudget_AndTheBudgetKeepsWorkingAfterwards()
    {
        var (_, client) = NewUser();
        var accountId = await ReadIdAsync(await CreateBudgetAsync(client));
        var category = new CreateCategoryInput { Name = "Groceries", Description = "Food", TypeId = MovementType.MoneySpending.Key };
        var paymentMethod = new { name = "Debit Card", description = "Card", typeId = MovementType.MoneySpending.Key };

        var first = await client.PostAsJsonAsync($"v1/account/{accountId}/category", category, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var second = await client.PostAsJsonAsync($"v1/account/{accountId}/category", category with { Name = "Travel" },
            ComponentTestJson.Options, TestContext.Current.CancellationToken);
        // A refused command must not leave the cached aggregate failing every later command.
        var afterRefusal = await client.PostAsJsonAsync($"v1/account/{accountId}/payment-method", paymentMethod,
            ComponentTestJson.Options, TestContext.Current.CancellationToken);

        first.StatusCode.Should().Be(HttpStatusCode.OK);
        second.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(second)).Should().Be(16_004);
        afterRefusal.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Limits_AreNotEnforced_BeforeThePlansArrive()
    {
        await using var factory = new AccountsApiFactory();
        var user = new TestUser(Guid.NewGuid(), "Users");
        using var client = factory.CreateAuthenticatedClient(user);

        var created = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => CreateBudgetAsync(client, factory)));
        var accountId = await ReadIdAsync(created[0]);
        var entitlements = await ReadAsync<AccountEntitlementsOutput>(
            await client.GetAsync($"v1/me/entitlements?accountId={accountId}", TestContext.Current.CancellationToken));

        created.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK, "a messaging outage must not block budgets");
        entitlements.Plan.Code.Should().Be("unknown");
        entitlements.Features[Features.ReportsExport].Should().BeFalse("features still fail closed");
    }

    private (TestUser User, HttpClient Client) NewUser()
    {
        var user = new TestUser(Guid.NewGuid(), "Users");
        return (user, _factory.CreateAuthenticatedClient(user));
    }

    private Task<HttpResponseMessage> CreateBudgetAsync(HttpClient client) => CreateBudgetAsync(client, _factory);

    private static async Task<HttpResponseMessage> CreateBudgetAsync(HttpClient client, AccountsApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var currency = await scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>()
            .GetByIsoAsync("BRL", CancellationToken.None);
        return await client.PostAsJsonAsync("v1/Account", new AccountInput("Family", currency!.Id.ToString()),
            ComponentTestJson.Options);
    }

    private async Task<int> ListBudgetsAsync(HttpClient client, TestUser user)
    {
        using var scope = _factory.Services.CreateScope();
        var usage = scope.ServiceProvider.GetRequiredService<IAccountUsageQueries>();
        return (int)(await usage.GetAsync(Guid.NewGuid(), user.Id, DateTime.UtcNow, CancellationToken.None)).Budgets;
    }

    private static async Task<Guid> ReadIdAsync(HttpResponseMessage response)
        => Guid.Parse((await ReadAsync<AccountOutput>(response)).Id);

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

    private static PlanSnapshotInput Plan(string code, bool isDefault, long? budgets, long? categories)
        => new(code, code, isDefault,
            new Dictionary<string, bool>
            {
                [Features.ReportsExport] = false,
                [Features.ReportsAdvanced] = false,
                [Features.BankingAutoImport] = false,
                [Features.SupportPriority] = false,
            },
            new Dictionary<string, long?>
            {
                [Limits.BudgetsMax] = budgets,
                [Limits.MembersMax] = 5,
                [Limits.CustomCategoriesMax] = categories,
                [Limits.MonthlyTransactionsMax] = 100,
                [Limits.HistoryMonths] = 12,
                [Limits.AttachmentsStorageMb] = 50,
            });
}
