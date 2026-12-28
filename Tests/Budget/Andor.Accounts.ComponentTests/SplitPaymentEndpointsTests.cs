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

/// <summary>A purchase paid with more than one method (a meal card and a credit card): one row, one movement per method.</summary>
public sealed class SplitPaymentEndpointsTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, Guid Food, Guid Meal, Guid Card, Guid Other)
    {
        public string Movements => $"v1/account/{AccountId}/financial-movement";

        public RegisterFinancialMovementInput Receipt(decimal total, params MovementPaymentInput[] payments) => new()
        {
            Date = DateTime.UtcNow, Name = "CONTINENTE", Value = total, PaymentMethodId = Meal, StatusId = 1, SubCategoryId = Food,
            Payments = [.. payments],
        };
    }

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Alimentação");
        var market = await CreateSubCategoryAsync(owner, accountId, category.Id, "Supermercado");
        var meal = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Vale Alimentação", Kind = 2 });
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Visa", Kind = 3, ClosingDay = 28, DueDay = 5 });
        var other = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Dinheiro vivo", Kind = 1 });
        return new Budget(accountId, owner, Guid.Parse(market.Id), Guid.Parse(meal.Id), Guid.Parse(card.Id), Guid.Parse(other.Id));
    }

    private static Task<HttpResponseMessage> PostAsync(Budget b, RegisterFinancialMovementInput input)
        => b.Owner.PostAsJsonAsync(b.Movements, input, ComponentTestJson.Options, Ct);

    private static async Task<List<FinancialMovementOutput>> ListAsync(Budget b)
    {
        var now = DateTime.UtcNow;
        var body = await b.Owner.GetStringAsync($"{b.Movements}?year={now.Year}&month={now.Month}", Ct);
        var items = JsonDocument.Parse(body).RootElement.GetProperty("data").GetProperty("items");
        return JsonSerializer.Deserialize<List<FinancialMovementOutput>>(items.GetRawText(), ComponentTestJson.Options)!;
    }

    /// <summary>The usual receipt: 200 paid 165 with the meal card and the rest on the credit card; returns the id.</summary>
    private static async Task<string?> CreateSplitAsync(Budget b)
    {
        var created = JsonDocument.Parse(await (await PostAsync(b, b.Receipt(200m, new(b.Meal, 165m), new(b.Card)))).Content.ReadAsStringAsync(Ct));
        return created.RootElement.GetProperty("data").GetProperty("id").GetString();
    }

    [Fact]
    public async Task ThePurchaseIsOneRow_WithItsPayments_AndTheLastTakesTheRest()
    {
        var b = await CreateAsync();

        var response = await PostAsync(b, b.Receipt(200m, new(b.Meal, 165m), new(b.Card)));
        var rows = await ListAsync(b);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var row = rows.Should().ContainSingle().Subject;
        row.Value.Should().Be(200m);
        row.Payments!.Select(p => (p.Name, p.Value)).Should().Equal(("Vale Alimentação", 165m), ("Visa", 35m));
    }

    [Fact]
    public async Task EachPaymentIsInItsOwnMethod_TheCardOnesLandInAnInvoice()
    {
        var b = await CreateAsync();
        await PostAsync(b, b.Receipt(200m, new(b.Meal, 165m), new(b.Card)));

        var methods = JsonDocument.Parse(await b.Owner.GetStringAsync($"v1/account/{b.AccountId}/payment-method", Ct));
        var card = methods.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
            .First(m => m.GetProperty("name").GetString() == "Visa");

        card.GetProperty("openInvoice").GetProperty("used").GetDecimal().Should().Be(35m);
    }

    [Fact]
    public async Task DeletingThePurchaseTakesAllItsPayments_AndRestoringBringsThemBack()
    {
        var b = await CreateAsync();
        var id = await CreateSplitAsync(b);

        (await b.Owner.DeleteAsync($"{b.Movements}/{id}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ListAsync(b)).Should().BeEmpty();

        (await b.Owner.PostAsync($"{b.Movements}/{id}/restore", null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ListAsync(b)).Should().ContainSingle().Which.Payments.Should().HaveCount(2);
    }

    [Fact]
    public async Task ACardPaymentInInstallments_IsOnePayment_AndTheWholePurchaseGoesAndComesBackTogether()
    {
        var b = await CreateAsync();

        var response = await PostAsync(b, b.Receipt(200m, new(b.Meal, 80m), new(b.Card, null, new MovementInstallmentsInput(4))));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var row = (await ListAsync(b)).Should().ContainSingle().Subject;
        row.Value.Should().Be(200m);
        row.Payments!.Select(p => (p.Name, p.Value, p.Installments)).Should().Equal(("Vale Alimentação", 80m, (int?)null), ("Visa", 120m, 4));

        var id = row.Id;
        (await b.Owner.DeleteAsync($"{b.Movements}/{id}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ListAsync(b)).Should().BeEmpty();
        (await b.Owner.PostAsync($"{b.Movements}/{id}/restore", null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ListAsync(b)).Should().ContainSingle().Which.Payments!.Last().Installments.Should().Be(4);
    }

    [Fact]
    public async Task ACardPaymentCanFollowTheBanksOwnPlan_ItsValuesAreWhatIsCharged()
    {
        var b = await CreateAsync();
        var today = DateTime.UtcNow;
        MovementInstallmentRowInput[] plan = [new(1, today, 62m), new(2, today.AddMonths(1), 62m)];

        var response = await PostAsync(b, b.Receipt(200m, new(b.Meal, 80m), new(b.Card, null, new MovementInstallmentsInput(2, [.. plan]))));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var row = (await ListAsync(b)).Should().ContainSingle().Subject;
        row.Payments!.Select(p => (p.Name, p.Value, p.Installments)).Should().Equal(("Vale Alimentação", 80m, (int?)null), ("Visa", 124m, 2));
        (await PostAsync(b, b.Receipt(200m, new(b.Meal, 80m), new(b.Card, null, new MovementInstallmentsInput(3, [.. plan])))))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "the plan must have one row per installment");
    }

    [Fact]
    public async Task Installments_FromTwoToFortyEight_OnAnyMethod()
    {
        var b = await CreateAsync();

        (await PostAsync(b, b.Receipt(100m, new(b.Meal, 10m), new(b.Card, null, new MovementInstallmentsInput(1))))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(b, b.Receipt(100m, new(b.Meal, 10m), new(b.Card, null, new MovementInstallmentsInput(121))))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ListAsync(b)).Should().BeEmpty("nothing is saved when a payment is refused");
        (await PostAsync(b, b.Receipt(100m, new(b.Meal, 30m, new MovementInstallmentsInput(3)), new(b.Card)))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task APurchaseSplitByCategoryAndMethod_SharesTheCategoriesOverEveryPayment()
    {
        var b = await CreateAsync();
        var category = await CreateCategoryAsync(b.Owner, b.AccountId, "Casa");
        var cleaning = Guid.Parse((await CreateSubCategoryAsync(b.Owner, b.AccountId, category.Id, "Limpeza")).Id);

        var response = await PostAsync(b, b.Receipt(200m, new(b.Meal, 50m), new(b.Card, null, new MovementInstallmentsInput(3))) with
        {
            SubCategoryId = null,
            Lines = [new MovementLineInput(b.Food, 150m), new MovementLineInput(cleaning, 50m)],
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var row = (await ListAsync(b)).Should().ContainSingle().Subject;
        row.Split!.Lines.Select(l => l.Value).Should().Equal(37.50m, 12.50m);
    }

    private static Task<HttpResponseMessage> EditAsync(Budget b, string? id, decimal total, string name, params MovementPaymentInput[] payments)
        => b.Owner.PutAsJsonAsync($"{b.Movements}/{id}", new ModifyFinancialMovementInput
        {
            Date = DateTime.UtcNow, Name = name, Value = total, PaymentMethodId = payments[0].PaymentMethodId, StatusId = 1, SubCategoryId = b.Food,
            Payments = [.. payments],
        }, ComponentTestJson.Options, Ct);

    [Fact]
    public async Task EditingThePurchase_ChangesItsNameAndValues_AndKeepsOneRow()
    {
        var b = await CreateAsync();
        var id = await CreateSplitAsync(b);

        var response = await EditAsync(b, id, 220m, "PINGO DOCE", new(b.Meal, 150m), new(b.Card));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var row = (await ListAsync(b)).Should().ContainSingle().Subject;
        row.Name.Should().Be("PINGO DOCE");
        row.Value.Should().Be(220m);
        row.Payments!.Select(p => (p.Name, p.Value)).Should().Equal(("Vale Alimentação", 150m), ("Visa", 70m));
    }

    [Fact]
    public async Task EditingThePurchase_CanChangeMethodsAddAPaymentAndPutTheCardInInstallments()
    {
        var b = await CreateAsync();
        var id = await CreateSplitAsync(b);

        var response = await EditAsync(b, id, 200m, "CONTINENTE", new(b.Other, 20m), new(b.Meal, 80m), new(b.Card, null, new MovementInstallmentsInput(3)));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var row = (await ListAsync(b)).Should().ContainSingle().Subject;
        row.Payments!.Select(p => (p.Name, p.Value, p.Installments)).Should()
            .BeEquivalentTo([("Dinheiro vivo", 20m, (int?)null), ("Vale Alimentação", 80m, (int?)null), ("Visa", 100m, (int?)3)]);
    }

    [Fact]
    public async Task EditingThePurchase_ThePaymentThatLeftDoesNotComeBack_AndTheWholeStillGoesAndComes()
    {
        var b = await CreateAsync();
        var id = await CreateSplitAsync(b);
        await EditAsync(b, id, 200m, "CONTINENTE", new(b.Meal, 100m), new(b.Other, 60m), new(b.Card));

        var response = await EditAsync(b, id, 200m, "CONTINENTE", new(b.Meal, 150m), new(b.Card));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        (await ListAsync(b)).Should().ContainSingle().Which.Payments.Should().HaveCount(2);

        (await b.Owner.DeleteAsync($"{b.Movements}/{id}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await b.Owner.PostAsync($"{b.Movements}/{id}/restore", null, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ListAsync(b)).Should().ContainSingle().Which.Payments!.Select(p => p.Name).Should().Equal("Vale Alimentação", "Visa");
    }

    [Fact]
    public async Task DeletingTheMethodOfOnePayment_DiscardsTheWholePurchaseOfTheTrash_AsOneItem()
    {
        var b = await CreateAsync();
        var id = await CreateSplitAsync(b);
        (await b.Owner.DeleteAsync($"{b.Movements}/{id}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        var card = $"v1/account/{b.AccountId}/payment-method/{b.Card}";

        (await ErrorAsync(await b.Owner.DeleteAsync(card, Ct))).Should().Be((16_215, "1"));
        (await b.Owner.DeleteAsync($"{card}?discardTrashed=true", Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await b.Owner.PostAsync($"{b.Movements}/{id}/restore", null, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ListAsync(b)).Should().BeEmpty();
    }

    [Fact]
    public async Task EditingThePurchase_RefusesOnePaymentOnly()
    {
        var b = await CreateAsync();
        var id = await CreateSplitAsync(b);

        var response = await EditAsync(b, id, 200m, "CONTINENTE", new MovementPaymentInput(b.Meal));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ListAsync(b)).Should().ContainSingle().Which.Payments.Should().HaveCount(2);
    }

    [Fact]
    public async Task APurchaseInPayments_CannotBeEditedWithoutItsPayments()
    {
        var b = await CreateAsync();
        var id = await CreateSplitAsync(b);

        var response = await b.Owner.PutAsJsonAsync($"{b.Movements}/{id}", new ModifyFinancialMovementInput
        {
            Date = DateTime.UtcNow, Name = "CONTINENTE", Value = 190m, PaymentMethodId = b.Meal, StatusId = 1, SubCategoryId = b.Food,
        }, ComponentTestJson.Options, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Refusals_OneMethodTooManyMethodsRepeatedOnesNoRoomForTheLast_Installments()
    {
        var b = await CreateAsync();
        MovementPaymentInput[] four = [new(b.Meal, 10m), new(b.Card, 10m), new(b.Other, 10m), new(Guid.NewGuid())];

        (await PostAsync(b, b.Receipt(100m, new MovementPaymentInput(b.Meal)))).StatusCode.Should().Be(HttpStatusCode.BadRequest, "one payment is not a split");
        (await PostAsync(b, b.Receipt(100m, four))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(b, b.Receipt(100m, new(b.Meal, 10m), new(b.Meal)))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(b, b.Receipt(100m, new(b.Meal, 100m), new(b.Card)))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(b, b.Receipt(100m, new(b.Meal, 10m), new(b.Card)) with { Installments = new MovementInstallmentsInput(3) }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(b, b.Receipt(100m, new(b.Meal, 10m), new(b.Card)) with { RepeatMonthly = true }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(b, b.Receipt(100m, new(b.Meal, 10m), new(b.Card)) with { StatusId = 2, Date = DateTime.UtcNow.AddDays(10) }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a planned one would never realize: parts do not change");
    }
}
