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

/// <summary>A purchase in installments: one movement per month, deleted or edited one or the following.</summary>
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

    private static Task<HttpResponseMessage> ConvertAsync(Budget b, FinancialMovementOutput single, int count, Guid? method = null)
        => b.Owner.PutAsJsonAsync($"{b.Movements}/{single.Id}", new ModifyFinancialMovementInput
        {
            Date = single.Date, Name = single.Name, Value = single.Value, PaymentMethodId = method ?? b.Card, StatusId = 1,
            SubCategoryId = b.Home, Installments = new MovementInstallmentsInput(count),
        }, ComponentTestJson.Options, Ct);

    [Fact]
    public async Task ASingleCardExpense_CanBeTurnedIntoInstallmentsOnEdit()
    {
        var b = await CreateAsync();
        var single = await PostAsync(b, b.Sofa() with { Installments = null, Value = 300m });

        var response = await ConvertAsync(b, single, 3);
        var series = await SeriesAsync(b, single.Id.ToString()!);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        series.Select(r => (r.Number, r.Value)).Should().Equal((1, 100m), (2, 100m), (3, 100m));
        series[0].Id.Should().Be(single.Id.ToString());
        (await InMonthAsync(b, 1))!.Value.Should().Be(100m);
    }

    [Fact]
    public async Task ASingleExpenseCanBeConverted_OnAnyMethod_NotAnInstallmentAlready()
    {
        var b = await CreateAsync();
        var debit = await PostAsync(b, b.Sofa(b.Debit) with { Installments = null, Value = 300m });
        var inInstallments = await PostAsync(b, b.Sofa() with { Installments = new MovementInstallmentsInput(3), Value = 300m });

        (await ConvertAsync(b, debit, 3, b.Debit)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ConvertAsync(b, inInstallments, 4)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ConvertAsync(b, await PostAsync(b, b.Sofa() with { Installments = null }), 1)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task TheSeriesBringsTheCategoryLinesOfEachInstallment()
    {
        var b = await CreateAsync();
        var house = await CreateCategoryAsync(b.Owner, b.AccountId, "Serviços");
        var warranty = Guid.Parse((await CreateSubCategoryAsync(b.Owner, b.AccountId, house.Id, "Garantia")).Id);
        var first = await PostAsync(b, b.Sofa() with
        {
            Value = 300m, SubCategoryId = null, Installments = new MovementInstallmentsInput(3),
            Lines = [new MovementLineInput(b.Home, 240m), new MovementLineInput(warranty, 60m)],
        });

        var series = await SeriesAsync(b, first.Id.ToString()!);

        series.Should().OnlyContain(r => r.Lines.Sum(l => l.Value) == r.Value);
        series.SelectMany(r => r.Lines).GroupBy(l => l.SubCategoryId).Select(g => g.Sum(l => l.Value))
            .Should().BeEquivalentTo([240m, 60m]);
    }

    [Theory]
    [InlineData(true, true, "all")]
    [InlineData(false, true, "all")]
    [InlineData(true, false, "all")]
    [InlineData(true, true, "this")]
    [InlineData(false, true, "this")]
    [InlineData(true, true, "following")]
    public async Task ASplitPurchaseIn12_IsReplannedAndEditedInAll(bool split, bool withPlan, string scope)
    {
        var b = await CreateAsync();
        var house = await CreateCategoryAsync(b.Owner, b.AccountId, "Serviços");
        var warranty = Guid.Parse((await CreateSubCategoryAsync(b.Owner, b.AccountId, house.Id, "Garantia")).Id);
        var first = await PostAsync(b, b.Sofa() with
        {
            Value = 2135.46m, SubCategoryId = split ? null : b.Home, Installments = new MovementInstallmentsInput(12),
            Lines = split ? [new MovementLineInput(b.Home, 1835.46m), new MovementLineInput(warranty, 300m)] : null,
        });
        var before = await SeriesAsync(b, first.Id.ToString()!);
        var plan = before.Select(r => new MovementInstallmentRowInput(r.Number, r.Date, 200m)).ToList();

        var response = await b.Owner.PutAsJsonAsync($"{b.Movements}/{first.Id}?scope={scope}", new ModifyFinancialMovementInput
        {
            Date = before[0].Date, Name = "IKEA SOFA", Value = 200m, PaymentMethodId = b.Card, StatusId = 1,
            SubCategoryId = split ? null : b.Home, Lines = split ? [new MovementLineInput(b.Home, 175m), new MovementLineInput(warranty, 25m)] : null, Plan = withPlan ? plan : null,
        }, ComponentTestJson.Options, Ct).WaitAsync(TimeSpan.FromSeconds(15), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var after = await SeriesAsync(b, first.Id.ToString()!);
        // without a plan only the edited one takes the new amount: a bank plan has a different one in each
        after.Should().OnlyContain(r => !withPlan || r.Value == 200m);
        after.Should().OnlyContain(r => !split || r.Lines.Sum(l => l.Value) == r.Value);
    }

    /// <summary>A real 12× plan with interest and stamp duty: decreasing values, two payments before the first closing.</summary>
    [Fact]
    public async Task TheBankPlan_IsSavedAsPrinted_WithTwoInstallmentsInTheFirstInvoice()
    {
        var b = await CreateAsync();
        var card = await CreatePaymentMethodAsync(b.Owner, b.AccountId,
            new CreatePaymentMethodInput { Name = "Montepio", Kind = 3, ClosingDay = 15, DueDay = 25 });
        decimal[] values = [44.33m, 44.26m, 44.19m, 44.12m, 44.06m, 43.99m, 43.92m, 43.85m, 43.78m, 43.70m, 43.63m, 43.61m];
        var plan = values.Select((v, i) => new MovementInstallmentRowInput(i + 1,
            i == 0 ? new DateTime(2026, 3, 2, 12, 0, 0, DateTimeKind.Utc) : new DateTime(2026, 3, 9, 12, 0, 0, DateTimeKind.Utc).AddMonths(i - 1), v))
            .ToList();

        var first = await PostAsync(b, b.Sofa(Guid.Parse(card.Id)) with
        {
            Date = plan[0].Date, Value = 527.44m, Installments = new MovementInstallmentsInput(12, plan),
        });
        var march = JsonDocument.Parse(await b.Owner.GetStringAsync($"{b.Movements}?year=2026&month=3", Ct))
            .RootElement.GetProperty("data").GetProperty("items");
        var movements = JsonSerializer.Deserialize<List<FinancialMovementOutput>>(march.GetRawText(), ComponentTestJson.Options)!;

        first.Installment!.GroupTotal.Should().Be(527.44m);
        movements.Select(m => m.Value).Should().BeEquivalentTo([44.33m, 44.26m]);
        movements.Should().OnlyContain(m => m.Invoice!.Year == 2026 && m.Invoice.Month == 3);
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
    public async Task TheSeries_IsReadFromAnyInstallment_AndItsDatesAndValuesSavedWithTheEdit()
    {
        var b = await CreateAsync();
        await PostAsync(b, b.Sofa() with { Installments = new MovementInstallmentsInput(3), Value = 300m });
        var second = (await InMonthAsync(b, 1))!;
        var before = await SeriesAsync(b, second.Id.ToString()!);
        var plan = new List<MovementInstallmentRowInput>
        {
            new(2, before[1].Date.AddDays(-20), 90m),
            new(3, before[1].Date.AddDays(-20).AddMonths(1), 110m),
        };

        var response = await b.Owner.PutAsJsonAsync($"{b.Movements}/{second.Id}", new ModifyFinancialMovementInput
        {
            Date = second.Date, Name = "IKEA SOFA", Value = second.Value, PaymentMethodId = b.Card, StatusId = 2, SubCategoryId = b.Home,
            Plan = plan,
        }, ComponentTestJson.Options, Ct);
        var after = await SeriesAsync(b, before[0].Id);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        before.Select(r => (r.Number, r.Value)).Should().Equal((1, 100m), (2, 100m), (3, 100m));
        after.Select(r => r.Value).Should().Equal(100m, 90m, 110m);
        after.Select(r => r.Date.Date).Should().Equal(before[0].Date.Date, plan[0].Date.Date, plan[1].Date.Date);
        var expected = InvoiceOfDay(plan[1].Date);
        (after[2].Invoice!.Year, after[2].Invoice!.Month).Should().Be(expected);
    }

    [Fact]
    public async Task APlanThatGoesBackInTime_IsRefused_AndNothingChanges()
    {
        var b = await CreateAsync();
        var first = await PostAsync(b, b.Sofa() with { Installments = new MovementInstallmentsInput(3), Value = 300m });
        var before = await SeriesAsync(b, first.Id.ToString()!);

        var response = await b.Owner.PutAsJsonAsync($"{b.Movements}/{first.Id}", new ModifyFinancialMovementInput
        {
            Date = first.Date, Name = "IKEA SOFA", Value = first.Value, PaymentMethodId = b.Card, StatusId = 1, SubCategoryId = b.Home,
            Plan = [new(3, before[0].Date.AddDays(-1), 100m)],
        }, ComponentTestJson.Options, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorAsync(response)).Code.Should().Be(16_057);
        (await SeriesAsync(b, first.Id.ToString()!)).Should().BeEquivalentTo(before);
    }

    private static async Task<List<InstallmentSeriesRowOutput>> SeriesAsync(Budget b, string id)
        => await ReadAsync<List<InstallmentSeriesRowOutput>>(await b.Owner.GetAsync($"{b.Movements}/{id}/installments", Ct));

    /// <summary>The card closes on day 28.</summary>
    private static (int, int) InvoiceOfDay(DateTime day)
    {
        var month = day.Day > 28 ? day.AddMonths(1) : day;
        return (month.Year, month.Month);
    }

    [Fact]
    public async Task ChangingTheClosingDay_MovesThePurchasesToTheNewInvoices()
    {
        var b = await CreateAsync();
        var next = DateTime.UtcNow.AddMonths(1);
        var onTheClosingDay = new DateTime(next.Year, next.Month, 28, 12, 0, 0, DateTimeKind.Utc);
        var sofa = await PostAsync(b, b.Sofa() with { Date = onTheClosingDay, Value = 300m, Installments = new MovementInstallmentsInput(3) });
        var lamp = await PostAsync(b, b.Sofa() with { Date = onTheClosingDay.AddDays(-10), Name = "LAMP", Value = 50m, Installments = null });
        var before = await SeriesAsync(b, sofa.Id.ToString()!);

        (await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/payment-method/{b.Card}",
            new UpdatePaymentMethodInput { Name = "Visa", ClosingDay = 27, DueDay = 5 }, ComponentTestJson.Options, Ct)).EnsureSuccessStatusCode();

        // the CardInvoicesReassigner runs after the edit, from the event
        static int Index(MovementInvoiceOutput? i) => (i!.Year * 12) + i.Month;
        var after = before;
        for (var attempt = 0; attempt < 50 && Index(after[0].Invoice) == Index(before[0].Invoice); attempt++)
        {
            await Task.Delay(100, Ct);
            after = await SeriesAsync(b, sofa.Id.ToString()!);
        }

        var lampAfter = await ReadAsync<FinancialMovementOutput>(await b.Owner.GetAsync($"{b.Movements}/{lamp.Id}", Ct));
        after.Select(r => Index(r.Invoice)).Should().Equal(before.Select(r => Index(r.Invoice) + 1),
            "bought on the 28th, after the new closing on the 27th");
        Index(lampAfter.Invoice).Should().Be(Index(lamp.Invoice), "bought before both closing days");
    }

    [Fact]
    public async Task AChosenInvoice_IsKeptWhenTheClosingDayChanges()
    {
        var b = await CreateAsync();
        var next = DateTime.UtcNow.AddMonths(1);
        var date = new DateTime(next.Year, next.Month, 28, 12, 0, 0, DateTimeKind.Utc);
        var chosen = new DateTime(next.Year, next.Month, 1).AddMonths(5);
        var sofa = await PostAsync(b, b.Sofa() with
        {
            Date = date, Value = 300m,
            Installments = new MovementInstallmentsInput(3, null, [new MovementInstallmentInvoiceInput(3, chosen.Year, chosen.Month)]),
        });
        var before = await SeriesAsync(b, sofa.Id.ToString()!);

        (await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/payment-method/{b.Card}",
            new UpdatePaymentMethodInput { Name = "Visa", ClosingDay = 27, DueDay = 5 }, ComponentTestJson.Options, Ct)).EnsureSuccessStatusCode();

        static int Index(MovementInvoiceOutput? i) => (i!.Year * 12) + i.Month;
        var after = before;
        for (var attempt = 0; attempt < 50 && Index(after[0].Invoice) == Index(before[0].Invoice); attempt++)
        {
            await Task.Delay(100, Ct);
            after = await SeriesAsync(b, sofa.Id.ToString()!);
        }

        before.Select(r => r.InvoiceIsManual).Should().Equal(false, false, true);
        (after[2].Invoice!.Year, after[2].Invoice!.Month).Should().Be((chosen.Year, chosen.Month));
        Index(after[0].Invoice).Should().Be(Index(before[0].Invoice) + 1);
        Index(after[1].Invoice).Should().Be(Index(before[1].Invoice) + 1);
    }

    [Fact]
    public async Task TenYearsOfInstallments_AreCreatedAndEditedTogether()
    {
        var b = await CreateAsync();
        var first = await PostAsync(b, b.Sofa(b.Debit) with
        {
            Date = DateTime.UtcNow.Date, Value = 12000m, Installments = new MovementInstallmentsInput(120),
        });
        var rows = await SeriesAsync(b, first.Id.ToString()!);

        (await b.Owner.PutAsJsonAsync($"{b.Movements}/{rows[0].Id}?scope=all", new ModifyFinancialMovementInput
        {
            Date = rows[0].Date, Name = "CAR", Value = rows[0].Value, PaymentMethodId = b.Debit, StatusId = 1, SubCategoryId = b.Home,
        }, ComponentTestJson.Options, Ct)).EnsureSuccessStatusCode();
        var last = await ReadAsync<FinancialMovementOutput>(await b.Owner.GetAsync($"{b.Movements}/{rows[^1].Id}", Ct));

        rows.Should().HaveCount(120);
        last.Name.Should().Be("CAR");
        last.Date.Date.Should().Be(DateTime.UtcNow.Date.AddMonths(119));
    }

    [Fact]
    public async Task PaidInstallments_ChangeLikeTheOthers()
    {
        var b = await CreateAsync();
        var first = await PostAsync(b, b.Sofa(b.Debit) with
        {
            Date = DateTime.UtcNow.Date.AddMonths(-2), Value = 300m, Installments = new MovementInstallmentsInput(4),
        });
        var rows = await SeriesAsync(b, first.Id.ToString()!);
        Task<HttpResponseMessage> EditAsync(int index, string name, Guid method, string scope, List<MovementInstallmentRowInput>? plan = null)
            => b.Owner.PutAsJsonAsync($"{b.Movements}/{rows[index].Id}?scope={scope}", new ModifyFinancialMovementInput
            {
                Date = rows[index].Date, Name = name, Value = rows[index].Value, PaymentMethodId = method, StatusId = 1, SubCategoryId = b.Home,
                Plan = plan,
            }, ComponentTestJson.Options, Ct);
        async Task<List<FinancialMovementOutput>> AllAsync()
        {
            var all = new List<FinancialMovementOutput>();
            foreach (var row in rows)
            {
                all.Add(await ReadAsync<FinancialMovementOutput>(await b.Owner.GetAsync($"{b.Movements}/{row.Id}", Ct)));
            }

            return all;
        }

        (await EditAsync(1, "NEW", b.Debit, "following")).EnsureSuccessStatusCode();
        var following = await AllAsync();
        (await EditAsync(3, "ALL", b.Card, "all")).EnsureSuccessStatusCode();
        var changed = await AllAsync();

        rows.Select(r => r.Paid).Should().Equal(true, true, true, false);
        following.Select(m => m.Name).Should().Equal("IKEA SOFA", "NEW", "NEW", "NEW");
        changed.Select(m => m.Name).Should().Equal("ALL", "ALL", "ALL", "ALL");
        changed.Should().OnlyContain(m => m.PaymentMethod.Id == b.Card.ToString() && m.Invoice != null);
    }

    [Fact]
    public async Task ThePlan_ChangesTheDateAndValueOfPaidInstallments()
    {
        var b = await CreateAsync();
        var first = await PostAsync(b, b.Sofa(b.Debit) with
        {
            Date = DateTime.UtcNow.Date.AddMonths(-2), Value = 300m, Installments = new MovementInstallmentsInput(4),
        });
        var before = await SeriesAsync(b, first.Id.ToString()!);

        (await b.Owner.PutAsJsonAsync($"{b.Movements}/{before[3].Id}", new ModifyFinancialMovementInput
        {
            Date = before[3].Date, Name = first.Name, Value = before[3].Value, PaymentMethodId = b.Debit, StatusId = 2, SubCategoryId = b.Home,
            Plan = [new(1, before[0].Date.AddDays(-3), 80m), new(2, before[1].Date.AddDays(-3), 90m)],
        }, ComponentTestJson.Options, Ct)).EnsureSuccessStatusCode();
        var after = await SeriesAsync(b, first.Id.ToString()!);

        before[0].Paid.Should().BeTrue();
        after.Select(r => r.Value).Should().Equal(80m, 90m, 75m, 75m);
        after[0].Date.Date.Should().Be(before[0].Date.Date.AddDays(-3));
        after[1].Paid.Should().BeTrue();
    }

    [Fact]
    public async Task APaidInstallmentMovedToTheFuture_IsPlannedAgain()
    {
        var b = await CreateAsync();
        var first = await PostAsync(b, b.Sofa(b.Debit) with
        {
            Date = DateTime.UtcNow.Date.AddMonths(-1), Value = 300m, Installments = new MovementInstallmentsInput(3),
        });
        var before = await SeriesAsync(b, first.Id.ToString()!);

        (await b.Owner.PutAsJsonAsync($"{b.Movements}/{before[0].Id}?scope=following", new ModifyFinancialMovementInput
        {
            Date = before[0].Date, Name = first.Name, Value = before[0].Value, PaymentMethodId = b.Debit, StatusId = 1, SubCategoryId = b.Home,
            Plan = before.Select(r => new MovementInstallmentRowInput(r.Number, r.Date.AddDays(10), r.Value)).ToList(),
        }, ComponentTestJson.Options, Ct)).EnsureSuccessStatusCode();
        var after = await SeriesAsync(b, first.Id.ToString()!);

        before.Select(r => r.Paid).Should().Equal(true, true, false);
        after.Select(r => r.Paid).Should().Equal(true, false, false);
    }

    [Fact]
    public async Task OutsideACard_TheFollowingOnesArePlanned_AndOnNoInvoice()
    {
        var b = await CreateAsync();

        var first = await PostAsync(b, b.Sofa(b.Debit) with { Value = 300m, Installments = new MovementInstallmentsInput(3) });
        var third = (await InMonthAsync(b, 2))!;

        first.StatusCode.Should().Be("realized");
        first.Invoice.Should().BeNull();
        third.Value.Should().Be(100m);
        third.Installment!.Number.Should().Be(3);
        third.StatusCode.Should().Be("planned");
        third.Invoice.Should().BeNull();
        third.AutoRealize.Should().BeTrue();
    }

    [Fact]
    public async Task ASplitCategoryPurchase_SharesEveryInstallmentInTheSameProportions()
    {
        var b = await CreateAsync();
        var house = await CreateCategoryAsync(b.Owner, b.AccountId, "Serviços");
        var warranty = Guid.Parse((await CreateSubCategoryAsync(b.Owner, b.AccountId, house.Id, "Garantia")).Id);

        var first = await PostAsync(b, b.Sofa() with
        {
            Value = 100m, SubCategoryId = null, Installments = new MovementInstallmentsInput(3),
            Lines = [new MovementLineInput(b.Home, 87.50m), new MovementLineInput(warranty, 12.50m)],
        });
        var second = (await InMonthAsync(b, 1))!;

        first.Value.Should().Be(33.34m);
        first.Split!.Lines.Select(l => l.Value).Should().Equal(29.18m, 4.16m);
        second.Value.Should().Be(33.33m);
        second.Split!.Lines.Select(l => l.Value).Should().Equal(29.17m, 4.16m);
    }

    [Fact]
    public async Task EditingThisAndTheFollowing_WithCategoryLines_KeepsThemAddingUp()
    {
        var b = await CreateAsync();
        var category = await CreateCategoryAsync(b.Owner, b.AccountId, "Serviços");
        var warranty = Guid.Parse((await CreateSubCategoryAsync(b.Owner, b.AccountId, category.Id, "Garantia")).Id);
        await PostAsync(b, b.Sofa() with
        {
            Value = 300m, SubCategoryId = null, Installments = new MovementInstallmentsInput(3),
            Lines = [new MovementLineInput(b.Home, 200m), new MovementLineInput(warranty, 100m)],
        });
        var second = (await InMonthAsync(b, 1))!;

        var response = await b.Owner.PutAsJsonAsync($"{b.Movements}/{second.Id}?scope=following", new ModifyFinancialMovementInput
        {
            Date = second.Date, Name = "IKEA SOFA", Value = 60m, PaymentMethodId = b.Card, StatusId = 2,
            Lines = [new MovementLineInput(b.Home, 30m), new MovementLineInput(warranty, 30m)],
        }, ComponentTestJson.Options, Ct);
        var third = (await InMonthAsync(b, 2))!;

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        third.Value.Should().Be(60m);
        third.Split!.Lines.Select(l => l.Value).Should().Equal(30m, 30m);
    }

    [Fact]
    public async Task ACashbackOfTheWholePurchase_MayBeLargerThanOneInstallment()
    {
        var b = await CreateAsync();
        var purchase = b.Sofa(b.Debit) with
        {
            Value = 300m, Installments = new MovementInstallmentsInput(10),
            Discount = new MovementDiscountInput(50m, "cashback", DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10))),
        };

        var first = await PostAsync(b, purchase);

        first.Value.Should().Be(30m);
        (await b.Owner.PostAsJsonAsync(b.Movements, purchase with { Value = 40m }, ComponentTestJson.Options, Ct))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "it gives back more than the purchase");
    }
}
