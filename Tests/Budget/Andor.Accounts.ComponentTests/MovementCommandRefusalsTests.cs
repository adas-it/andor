using System.Net;
using System.Net.Http.Json;
using Andor.Accounts.Contracts.Accounts.Requests;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.SubCategories;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>What the account refuses when a command points at things that do not exist in it, and nothing is saved.</summary>
public sealed class MovementCommandRefusalsTests : IAsyncLifetime
{
    private static readonly DateTime Today = DateTime.UtcNow.Date.AddHours(12);
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, string Tv, string Internet, string Debit, string Card);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var telecom = await CreateCategoryAsync(owner, accountId, "Moradia");
        var tv = await CreateSubCategoryAsync(owner, accountId, telecom.Id, "Aluguel");
        var internet = await CreateSubCategoryAsync(owner, accountId, telecom.Id, "Condominio");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Nubank", Kind = 3, ClosingDay = 10, DueDay = 20 });
        return new Budget(accountId, owner, tv.Id, internet.Id, debit.Id, card.Id);
    }

    private static RegisterFinancialMovementInput Simple(Budget b) => new()
    {
        Date = Today, Name = "MEO", Value = 50, SubCategoryId = Guid.Parse(b.Tv), PaymentMethodId = Guid.Parse(b.Debit), StatusId = 1,
    };

    private static Task<HttpResponseMessage> PostAsync(Budget b, RegisterFinancialMovementInput input)
        => b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

    private static async Task<int> MovementCountAsync(Budget b)
        => (await ListAsync<FinancialMovementOutput>(b.Owner,
            $"v1/account/{b.AccountId}/financial-movement?year={Today.Year}&month={Today.Month}&per_page=100")).Count;

    private static async Task AssertRefusedAsync(HttpResponseMessage response, string because)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, because);
        var (code, _) = await ErrorAsync(response);
        code.Should().BeGreaterThan(0, because);
    }

    [Fact]
    public async Task AMovementWithAnUnknownPaymentMethod_IsRefusedAndNotSaved()
    {
        var b = await CreateAsync();

        await AssertRefusedAsync(await PostAsync(b, Simple(b) with { PaymentMethodId = Guid.NewGuid() }), "the payment method is not in the account");

        (await MovementCountAsync(b)).Should().Be(0);
    }

    [Fact]
    public async Task AMovementWithAnUnknownSubCategory_IsRefusedAndNotSaved()
    {
        var b = await CreateAsync();

        await AssertRefusedAsync(await PostAsync(b, Simple(b) with { SubCategoryId = Guid.NewGuid() }), "the sub-category is not in the account");

        (await MovementCountAsync(b)).Should().Be(0);
    }

    [Fact]
    public async Task ASplitMovementWithAnUnknownLineSubCategory_IsRefusedAndNotSaved()
    {
        var b = await CreateAsync();
        var split = Simple(b) with
        {
            SubCategoryId = null,
            Lines = [new MovementLineInput(Guid.Parse(b.Tv), 25), new MovementLineInput(Guid.NewGuid(), 25)],
        };

        await AssertRefusedAsync(await PostAsync(b, split), "one line points at an unknown sub-category");

        (await MovementCountAsync(b)).Should().Be(0);
    }

    [Fact]
    public async Task AnInvoicePaymentForAnUnknownCard_IsRefusedAndNotSaved()
    {
        var b = await CreateAsync();
        var input = Simple(b) with { InvoiceCardId = Guid.NewGuid(), Invoice = new MovementInvoiceInput(Today.Year, Today.Month) };

        await AssertRefusedAsync(await PostAsync(b, input), "the card is not in the account");

        (await MovementCountAsync(b)).Should().Be(0);
    }

    [Fact]
    public async Task EditingAMovementWithAnUnknownPaymentMethod_KeepsTheMovementAsItWas()
    {
        var b = await CreateAsync();
        var created = await ReadAsync<FinancialMovementOutput>(await PostAsync(b, Simple(b)));

        var response = await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}",
            Simple(b) with { PaymentMethodId = Guid.NewGuid(), Value = 80 }, ComponentTestJson.Options, TestContext.Current.CancellationToken);

        await AssertRefusedAsync(response, "the payment method is not in the account");
        var current = await ReadAsync<FinancialMovementOutput>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}", TestContext.Current.CancellationToken));
        current.Value.Should().Be(50);
    }

    [Fact]
    public async Task EditingDeletingOrRestoringAMovementThatDoesNotExist_IsRefused()
    {
        var b = await CreateAsync();
        var missing = Guid.NewGuid();
        var url = $"v1/account/{b.AccountId}/financial-movement/{missing}";

        var edit = await b.Owner.PutAsJsonAsync(url, Simple(b), ComponentTestJson.Options, TestContext.Current.CancellationToken);
        var delete = await b.Owner.DeleteAsync(url, TestContext.Current.CancellationToken);
        var restore = await b.Owner.PostAsync($"{url}/restore", null, TestContext.Current.CancellationToken);

        await AssertRefusedAsync(edit, "there is no such movement to edit");
        await AssertRefusedAsync(delete, "there is no such movement to delete");
        await AssertRefusedAsync(restore, "there is no such movement to restore");
    }

    [Fact]
    public async Task ARecurrenceThatDoesNotExist_CannotBeReadOrStopped()
    {
        var b = await CreateAsync();
        var url = $"v1/account/{b.AccountId}/recurring-movement/{Guid.NewGuid()}";

        var read = await b.Owner.GetAsync(url, TestContext.Current.CancellationToken);
        var stop = await b.Owner.DeleteAsync(url, TestContext.Current.CancellationToken);

        read.StatusCode.Should().NotBe(HttpStatusCode.OK);
        stop.StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AccountDetailsWithAnUnknownCurrency_AreRefusedAndTheAccountKeepsItsName()
    {
        var b = await CreateAsync();

        var response = await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/update-details",
            new AccountDetails("Renamed", "other", Guid.NewGuid().ToString()), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        await AssertRefusedAsync(response, "the currency does not exist");
        var account = await b.Owner.GetStringAsync($"v1/account/{b.AccountId}", TestContext.Current.CancellationToken);
        account.Should().Contain("Family").And.NotContain("Renamed");
    }

    [Fact]
    public async Task ASubCategoryWithAnUnknownDefaultPaymentMethod_IsRefused()
    {
        var b = await CreateAsync();
        var categories = await ListAsync<Andor.Accounts.Contracts.Categories.Response.CategoryOutput>(b.Owner,
            $"v1/account/{b.AccountId}/category");
        var response = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/sub-category",
            new CreateSubCategoryInput { Name = "Streaming", CategoryId = Guid.Parse(categories[0].Id), DefaultPaymentMethodId = Guid.NewGuid() },
            ComponentTestJson.Options, TestContext.Current.CancellationToken);

        await AssertRefusedAsync(response, "the default payment method is not in the account");
    }
}
