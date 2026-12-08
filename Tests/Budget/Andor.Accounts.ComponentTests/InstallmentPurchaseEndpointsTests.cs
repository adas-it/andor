using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.ComponentTests.Common;
using FluentAssertions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>A card purchase in installments: one movement per invoice, deleted or edited one or the following.</summary>
public sealed class InstallmentPurchaseEndpointsTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, Guid Home, Guid Card, Guid Debit)
    {
        public string Movements => $"v1/account/{AccountId}/financial-movement";

        public RegisterFinancialMovementInput Sofa(Guid? method = null) => new()
        {
            Date = DateTime.UtcNow, Name = "IKEA SOFA", Value = 899m, PaymentMethodId = method ?? Card, StatusId = 1,
            SubCategoryId = Home, Installments = new MovementInstallmentsInput(10),
        };
    }

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var house = await CreateCategoryAsync(owner, accountId, "Casa");
        var furniture = await CreateSubCategoryAsync(owner, accountId, house.Id, "Móveis");
        var card = await CreatePaymentMethodAsync(owner, accountId,
            new CreatePaymentMethodInput { Name = "Visa", Kind = 3, ClosingDay = 28, DueDay = 5 });
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        return new Budget(accountId, owner, Guid.Parse(furniture.Id), Guid.Parse(card.Id), Guid.Parse(debit.Id));
    }

    private static async Task<FinancialMovementOutput> PostAsync(Budget b, RegisterFinancialMovementInput input)
        => await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(b.Movements, input, ComponentTestJson.Options, Ct));

    /// <summary>The purchase's movement of the month <paramref name="offset"/> months from now; null when there is none.</summary>
    private static async Task<FinancialMovementOutput?> InMonthAsync(Budget b, int offset)
    {
        var month = DateTime.UtcNow.AddMonths(offset);
        var body = await b.Owner.GetStringAsync($"{b.Movements}?year={month.Year}&month={month.Month}", Ct);
        var items = JsonDocument.Parse(body).RootElement.GetProperty("data").GetProperty("items");
        return JsonSerializer.Deserialize<List<FinancialMovementOutput>>(items.GetRawText(), ComponentTestJson.Options)!.SingleOrDefault();
    }

    [Fact]
    public async Task APurchaseIn10_IsOneMovementPerMonth_InConsecutiveInvoices()
    {
        var b = await CreateAsync();

        var first = await PostAsync(b, b.Sofa());
        var second = await InMonthAsync(b, 1);
        var last = await InMonthAsync(b, 9);

        first.Value.Should().Be(89.90m);
        first.Installment!.Number.Should().Be(1);
        first.Installment.Total.Should().Be(10);
        first.Installment.GroupTotal.Should().Be(899m);
        first.StatusCode.Should().Be("realized");
        second!.Installment!.Number.Should().Be(2);
        second.Installment.GroupId.Should().Be(first.Installment.GroupId);
        second.StatusCode.Should().Be("planned");
        last!.Installment!.Number.Should().Be(10);
        var invoice = new DateTime(first.Invoice!.Year, first.Invoice.Month, 1).AddMonths(9);
        (last.Invoice!.Year, last.Invoice.Month).Should().Be((invoice.Year, invoice.Month));
        (await InMonthAsync(b, 10)).Should().BeNull();
    }

    [Fact]
    public async Task DeletingThisAndTheFollowing_KeepsTheEarlierOnes()
    {
        var b = await CreateAsync();
        await PostAsync(b, b.Sofa());
        var fourth = (await InMonthAsync(b, 3))!;

        var response = await b.Owner.DeleteAsync($"{b.Movements}/{fourth.Id}?scope=following", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await InMonthAsync(b, 2))!.Installment!.GroupTotal.Should().Be(269.70m);
        (await InMonthAsync(b, 3)).Should().BeNull();
        (await InMonthAsync(b, 9)).Should().BeNull();
    }

    [Fact]
    public async Task AnEdit_ChangesOnlyThatOne_OrItAndTheFollowing()
    {
        var b = await CreateAsync();
        await PostAsync(b, b.Sofa());
        var second = (await InMonthAsync(b, 1))!;
        var third = (await InMonthAsync(b, 2))!;
        ModifyFinancialMovementInput Edit(FinancialMovementOutput m, decimal value) => new()
        {
            Date = m.Date, Name = m.Name, Value = value, PaymentMethodId = b.Card, StatusId = 2, SubCategoryId = b.Home,
        };

        var alone = await ReadAsync<FinancialMovementOutput>(
            await b.Owner.PutAsJsonAsync($"{b.Movements}/{second.Id}", Edit(second, 50m), ComponentTestJson.Options, Ct));
        var unchanged = (await InMonthAsync(b, 2))!.Value;
        await b.Owner.PutAsJsonAsync($"{b.Movements}/{third.Id}?scope=following", Edit(third, 70m), ComponentTestJson.Options, Ct);
        var tenth = (await InMonthAsync(b, 9))!;

        alone.Installment!.Number.Should().Be(2);
        alone.Invoice.Should().Be(second.Invoice);
        unchanged.Should().Be(89.90m);
        (await InMonthAsync(b, 1))!.Value.Should().Be(50m);
        tenth.Value.Should().Be(70m);
        tenth.Installment!.Number.Should().Be(10);
    }

    [Fact]
    public async Task InstallmentsWithoutACard_AreRefused()
    {
        var b = await CreateAsync();

        var response = await b.Owner.PostAsJsonAsync(b.Movements, b.Sofa(b.Debit), ComponentTestJson.Options, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorAsync(response)).Code.Should().Be(16_057);
        (await InMonthAsync(b, 0)).Should().BeNull();
    }
}
