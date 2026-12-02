using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Categories;
using Andor.Accounts.Contracts.Categories.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.Invites;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Contracts.SubCategories;
using Andor.Accounts.Contracts.SubCategories.Responses;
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

/// <summary>Shared HTTP helpers for the component tests that need budgets, members and classification items.</summary>
internal sealed class AccountsTestApi(AccountsApiFactory factory)
{
    public static readonly PlanSnapshotInput FreePlan = new("free", "Free", true,
        new Dictionary<string, bool>
        {
            [Features.ReportsExport] = false,
            [Features.ReportsAdvanced] = false,
            [Features.BankingAutoImport] = false,
            [Features.SupportPriority] = false,
        },
        new Dictionary<string, long?>
        {
            [Limits.BudgetsMax] = 5,
            [Limits.MembersMax] = 5,
            [Limits.CustomCategoriesMax] = 50,
            [Limits.MonthlyTransactionsMax] = null,
            [Limits.HistoryMonths] = 12,
            [Limits.AttachmentsStorageMb] = 50,
        });

    public async Task<(Guid AccountId, HttpClient Owner, TestUser User)> CreateBudgetAsync(string iso = "BRL")
    {
        using var scope = factory.Services.CreateScope();
        var currencies = scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>();
        var currency = await currencies.GetByIsoAsync(iso, CancellationToken.None);
        if (currency is null)
        {
            var lookup = Andor.Shared.Lookups.Currency.GetByISO(iso);
            var (_, newCurrency) = Andor.Accounts.Domain.Currencies.Currency.New(lookup.Name, lookup.ISO, lookup.Symbol,
                Andor.Accounts.Domain.Currencies.ValueObjects.CurrencyId.Load(lookup.Id));
            await currencies.PersistAsync(newCurrency!, CancellationToken.None);
            currency = newCurrency;
        }

        var user = new TestUser(Guid.NewGuid(), "Users");
        var client = factory.CreateAuthenticatedClient(user);
        var created = await ReadAsync<AccountOutput>(await client.PostAsJsonAsync("v1/Account",
            new AccountInput("Family", currency!.Id.ToString()), ComponentTestJson.Options));
        return (Guid.Parse(created.Id), client, user);
    }

    /// <summary>Invites a new user with <paramref name="role"/> and accepts as that user.</summary>
    public async Task<(HttpClient Client, TestUser User)> AddMemberAsync(HttpClient owner, Guid accountId, PermissionType role)
    {
        var user = new TestUser(Guid.NewGuid(), "Users");
        (await owner.PostAsJsonAsync($"v1/account/{accountId}/invites", new InviteInput(null, user.Id, role.Key),
            ComponentTestJson.Options)).EnsureSuccessStatusCode();
        var invites = await ReadAsync<ListInviteOutput>(await owner.GetAsync($"v1/account/{accountId}/invites"));
        var invite = invites.Items.Single(i => i.UserId == user.Id.ToString() || i.UserId == user.Id.ToString("D"));

        var client = factory.CreateAuthenticatedClient(user);
        (await client.PostAsJsonAsync($"v1/account/{accountId}/invites/{invite.Id}/answer", new AnswerInviteInput(true),
            ComponentTestJson.Options)).EnsureSuccessStatusCode();
        return (client, user);
    }

    public static async Task<CategoryOutput> CreateCategoryAsync(HttpClient client, Guid accountId, string name,
        MovementType? type = null, string? avatar = null, string? color = null)
        => await ReadAsync<CategoryOutput>(await client.PostAsJsonAsync($"v1/account/{accountId}/category",
            new CreateCategoryInput { Name = name, TypeId = (type ?? MovementType.MoneySpending).Key, Avatar = avatar, Color = color },
            ComponentTestJson.Options));

    public static async Task<SubCategoryOutput> CreateSubCategoryAsync(HttpClient client, Guid accountId, string categoryId,
        string name, string? defaultPaymentMethodId = null)
        => await ReadAsync<SubCategoryOutput>(await client.PostAsJsonAsync($"v1/account/{accountId}/sub-category",
            new CreateSubCategoryInput
            {
                Name = name,
                CategoryId = Guid.Parse(categoryId),
                DefaultPaymentMethodId = defaultPaymentMethodId is null ? null : Guid.Parse(defaultPaymentMethodId),
            }, ComponentTestJson.Options));

    public static async Task<PaymentMethodOutput> CreatePaymentMethodAsync(HttpClient client, Guid accountId,
        CreatePaymentMethodInput input)
        => await ReadAsync<PaymentMethodOutput>(await client.PostAsJsonAsync($"v1/account/{accountId}/payment-method",
            input, ComponentTestJson.Options));

    public static async Task<HttpResponseMessage> AddMovementAsync(HttpClient client, Guid accountId, string subCategoryId,
        string paymentMethodId, decimal value, DateTime? date = null)
        => await client.PostAsJsonAsync($"v1/account/{accountId}/financial-movement", new RegisterFinancialMovementInput
        {
            Date = date ?? DateTime.UtcNow,
            Description = "Teste",
            Value = value,
            SubCategoryId = Guid.Parse(subCategoryId),
            PaymentMethodId = Guid.Parse(paymentMethodId),
            StatusId = 1,
            AccountId = accountId,
        }, ComponentTestJson.Options);

    public static async Task<List<T>> ListAsync<T>(HttpClient client, string url)
    {
        var body = await client.GetStringAsync(url);
        using var document = JsonDocument.Parse(body);
        var items = document.RootElement.GetProperty("data").GetProperty("items");
        return JsonSerializer.Deserialize<List<T>>(items.GetRawText(), ComponentTestJson.Options)!;
    }

    public static async Task<(int Code, string? Inner)> ErrorAsync(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var error = document.RootElement.GetProperty("errors")[0];
        var code = error.GetProperty("code");
        var value = code.ValueKind == JsonValueKind.Object ? code.GetProperty("value").GetInt32() : code.GetInt32();
        var inner = error.TryGetProperty("innerMessage", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
        return (value, inner);
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response) where T : class
    {
        var body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue($"{(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<DefaultResponse<T>>(body, ComponentTestJson.Options)!.Data!;
    }
}
