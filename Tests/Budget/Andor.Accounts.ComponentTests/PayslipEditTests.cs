using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>A saved payslip edited as one thing: its incomes and deductions, in one request.</summary>
public sealed class PayslipEditTests : IAsyncLifetime
{
    private sealed class AnyPayslipExtractor : IDocumentExtractor
    {
        public bool IsConfigured => true;

        public Task<ExtractionResult> ExtractAsync(DocumentFile file, ExtractionContext context, CancellationToken cancellationToken)
            => Task.FromResult(new ExtractionResult(ExtractionStatus.Ok,
                new ProposedMovement { DocumentType = "payslip", Type = "income", Name = "ACME", Amount = 2000, PaidDate = "2026-10-22" }, 1, 1, "fake"));
    }

    private readonly AccountsApiFactory _factory = new();
    private HttpClient _owner = null!;
    private Guid _account, _salary, _meal, _tax, _social, _health, _bank, _withheld;
    private DateTime _date;

    public PayslipEditTests() => _factory.TestServices = services =>
    {
        services.RemoveAll<IDocumentExtractor>();
        _ = services.AddSingleton<IDocumentExtractor, AnyPayslipExtractor>();
    };

    private string Url => $"v1/account/{_account}/financial-movement";

    public async ValueTask InitializeAsync()
    {
        await _factory.PublishPlansAsync(1, FreePlan with
        {
            Limits = new Dictionary<string, long?>(FreePlan.Limits) { [Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits.AiImportsMonthly] = null },
        });
        (_account, _owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync("EUR");
        var income = await CreateCategoryAsync(_owner, _account, "Income", MovementType.MoneyDeposit);
        var taxes = await CreateCategoryAsync(_owner, _account, "Taxes");
        _salary = Guid.Parse((await CreateSubCategoryAsync(_owner, _account, income.Id, "Salary")).Id);
        _meal = Guid.Parse((await CreateSubCategoryAsync(_owner, _account, income.Id, "Meal")).Id);
        _tax = Guid.Parse((await CreateSubCategoryAsync(_owner, _account, taxes.Id, "Tax")).Id);
        _social = Guid.Parse((await CreateSubCategoryAsync(_owner, _account, taxes.Id, "Social")).Id);
        _health = Guid.Parse((await CreateSubCategoryAsync(_owner, _account, taxes.Id, "Health")).Id);
        _bank = Guid.Parse((await CreatePaymentMethodAsync(_owner, _account, new CreatePaymentMethodInput { Name = "Bank", Kind = 5 })).Id);
        _withheld = Guid.Parse((await CreatePaymentMethodAsync(_owner, _account, new CreatePaymentMethodInput { Name = "Withheld", Kind = 8 })).Id);
        var today = DateTime.UtcNow;
        _date = new DateTime(today.Year, today.Month, 10, 12, 0, 0, DateTimeKind.Utc);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    /// <summary>2,000 of salary, less 300 of tax and 220 of social security.</summary>
    private async Task<List<FinancialMovementOutput>> SaveAsync(bool repeat = false)
    {
        var file = new ByteArrayContent(System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 payslip /Type /Page"));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var draft = await ReadAsync<AiDraftOutput>(await _owner.PostAsync($"{Url}/ai-draft",
            new MultipartFormDataContent { { file, "file", "payslip.pdf" } }, TestContext.Current.CancellationToken));
        RegisterFinancialMovementInput Row(string name, decimal value, Guid sub, Guid method) => new()
        {
            Date = _date, Name = name, Value = value, SubCategoryId = sub, PaymentMethodId = method, StatusId = 1, RepeatMonthly = repeat ? true : null,
        };
        var saved = await ReadAsync<ImportResultOutput>(await _owner.PostAsJsonAsync($"{Url}/ai-draft/{draft.DraftId}/movements",
            new AiDraftMovementsInput
            {
                Movements = [Row("ACME", 2000, _salary, _bank), Row("TAX", 300, _tax, _withheld), Row("SOCIAL", 220, _social, _withheld)],
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken));
        return await PayslipAsync(Guid.Parse(saved.MovementIds[1]));
    }

    private async Task<List<FinancialMovementOutput>> PayslipAsync(Guid id)
        => await ReadAsync<List<FinancialMovementOutput>>(await _owner.GetAsync($"{Url}/{id}/payslip", TestContext.Current.CancellationToken));

    private async Task<HttpResponseMessage> PutAsync(Guid id, ModifyPayslipInput input)
        => await _owner.PutAsJsonAsync($"{Url}/{id}/payslip", input, ComponentTestJson.Options, TestContext.Current.CancellationToken);

    private async Task<List<FinancialMovementOutput>> MonthAsync(DateTime month)
    {
        var body = await _owner.GetStringAsync($"{Url}?year={month.Year}&month={month.Month}", TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(body);
        return JsonSerializer.Deserialize<List<FinancialMovementOutput>>(document.RootElement.GetProperty("data").GetProperty("items").GetRawText(),
            ComponentTestJson.Options)!;
    }

    private async Task<FinancialMovementOutput> NextMonthAsync()
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (await MonthAsync(_date.AddMonths(1)) is [var row])
            {
                return row;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("The next payslip was not created.");
    }

    private PayslipMovementInput Line(FinancialMovementOutput? saved, string name, decimal value, Guid sub, Guid method)
        => new() { Id = saved?.Id, Name = name, Value = value, SubCategoryId = sub, PaymentMethodId = method };

    [Fact]
    public async Task Edit_ChangesAddsAndTakesOutLines_AndMovesEveryOne()
    {
        var lines = await SaveAsync();
        lines.Select(x => x.Name).Should().Equal("ACME", "TAX", "SOCIAL");

        var day = _date.AddDays(2);
        // opened from a deduction: the list is of the whole payslip
        var response = await PutAsync(lines[1].Id, new ModifyPayslipInput
        {
            Date = day,
            StatusId = 2,
            AutoRealize = true,
            Movements =
            [
                new PayslipMovementInput
                {
                    Id = lines[0].Id, Name = "ACME", Value = 2100, PaymentMethodId = _bank,
                    Lines = [new MovementLineInput(_salary, 1900, "Base"), new MovementLineInput(_meal, 200, "Meal")],
                },
                Line(lines[1], "TAX", 320, _tax, _withheld),
                Line(null, "HEALTH", 50, _health, _withheld),
            ],
            RemovedIds = [lines[2].Id],
        });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var row = (await MonthAsync(_date)).Should().ContainSingle().Subject;
        row.Value.Should().Be(2100);
        row.Split!.Count.Should().Be(2);
        row.Attachments.Should().ContainSingle("the file stays on the income");
        row.Payslip!.Net.Should().Be(1730);
        row.Payslip.Deductions!.Select(x => (x.Name, x.Value)).Should().Equal(("TAX", 320), ("HEALTH", 50));
        (await PayslipAsync(row.Id)).Should().HaveCount(3).And.OnlyContain(x => x.Date.Day == day.Day && x.AutoRealize && x.StatusCode == "planned");

        // the line taken out does not come back with the payslip (it left earlier than the others)
        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
            var left = await context.Set<FinancialMovement>().IgnoreQueryFilters()
                .SingleAsync(x => x.Id == FinancialMovementId.Load(lines[2].Id), TestContext.Current.CancellationToken);
            context.Entry(left).Property(x => x.DeletedAt).CurrentValue = DateTime.UtcNow.AddHours(-1);
            _ = await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        (await _owner.DeleteAsync($"{Url}/{row.Id}", TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        (await _owner.PostAsync($"{Url}/{row.Id}/restore", null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        (await PayslipAsync(row.Id)).Select(x => x.Name).Should().Equal("ACME", "TAX", "HEALTH");
    }

    [Fact]
    public async Task Edit_IsAllOrNothing_AndKeepsAnIncome()
    {
        var lines = await SaveAsync();

        var invalid = await PutAsync(lines[0].Id, new ModifyPayslipInput
        {
            Date = _date, StatusId = 1,
            Movements = [Line(lines[0], "ACME", 2500, _salary, _bank), Line(lines[1], "TAX", 0, _tax, _withheld)],
        });
        invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await ErrorAsync(await PutAsync(lines[1].Id, new ModifyPayslipInput { Date = _date, StatusId = 1, RemovedIds = [lines[0].Id] })))
            .Code.Should().Be(16_218);
        (await PutAsync(lines[0].Id, new ModifyPayslipInput { Date = _date, StatusId = 1, RemovedIds = [Guid.NewGuid()] })).IsSuccessStatusCode
            .Should().BeFalse("the line is not of this payslip");

        // a valid edit after the refused ones saves only what it says
        (await PutAsync(lines[0].Id, new ModifyPayslipInput { Date = _date, StatusId = 1, Movements = [Line(lines[1], "TAX", 310, _tax, _withheld)] }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await PayslipAsync(lines[0].Id)).Select(x => x.Value).Should().Equal(2000, 310, 220);
    }

    [Fact]
    public async Task Edit_OfARepeatingPayslip_OnlyThis_KeepsTheNextMonths()
    {
        var lines = await SaveAsync(repeat: true);
        _ = await NextMonthAsync();

        (await PutAsync(lines[0].Id, new ModifyPayslipInput
        {
            Date = _date, StatusId = 1, Movements = [Line(lines[0], "ACME", 2400, _salary, _bank)], RemovedIds = [lines[2].Id],
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await MonthAsync(_date)).Should().ContainSingle().Which.Payslip!.Net.Should().Be(2100);
        var next = await NextMonthAsync();
        next.Value.Should().Be(2000);
        next.Payslip!.Net.Should().Be(1480);
    }

    [Fact]
    public async Task Edit_OfARepeatingPayslip_ThisAndTheNext_GivesThemTheSameLines()
    {
        _ = await SaveAsync(repeat: true);
        // from a later month, whose payslip has an id of its own
        var next = await PayslipAsync((await NextMonthAsync()).Id);

        (await PutAsync(next[0].Id, new ModifyPayslipInput
        {
            Date = next[0].Date, StatusId = 2, ApplyToFuture = true,
            Movements = [Line(next[0], "ACME", 2400, _salary, _bank), Line(null, "HEALTH", 50, _health, _withheld)],
            RemovedIds = [next[2].Id],
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await MonthAsync(_date)).Should().ContainSingle().Which.Payslip!.Net.Should().Be(1480, "the month before is not touched");
        // the month after the edited one exists only while the year does: planned movements are made through December
        var months = new[] { 1, 2 }.Select(_date.AddMonths).Where(m => m.Month > 2 || m.Year == _date.Year || m.Month == next[0].Date.Month);
        foreach (var month in months)
        {
            var row = (await MonthAsync(month)).Should().ContainSingle("the lines stay one payslip").Subject;
            row.Value.Should().Be(2400);
            row.Payslip!.Deductions!.Select(x => (x.Name, x.Value)).Should().Equal(("TAX", 300), ("HEALTH", 50));
        }

    }

    [Fact]
    public async Task Edit_StartsAndStopsRepeating()
    {
        var lines = await SaveAsync();
        (await PutAsync(lines[0].Id, new ModifyPayslipInput { Date = _date, StatusId = 1, RepeatMonthly = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await NextMonthAsync()).Payslip!.Net.Should().Be(1480);

        (await PutAsync(lines[0].Id, new ModifyPayslipInput { Date = _date, StatusId = 1, RepeatMonthly = false })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await MonthAsync(_date.AddMonths(1))).Should().BeEmpty();
        (await PayslipAsync(lines[0].Id)).Should().HaveCount(3).And.OnlyContain(x => !x.IsRecurring);
    }

    [Fact]
    public async Task ADeletedPayslip_ComesBackWhole()
    {
        var lines = await SaveAsync();
        (await _owner.DeleteAsync($"{Url}/{lines[0].Id}", TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        (await _owner.PostAsync($"{Url}/{lines[1].Id}/restore", null, TestContext.Current.CancellationToken)).IsSuccessStatusCode.Should().BeTrue();
        (await PayslipAsync(lines[0].Id)).Should().HaveCount(3);
    }
}
