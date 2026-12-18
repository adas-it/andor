using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.Accounts.RestApi;
using Andor.ComponentTests.Common;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;

namespace Andor.Accounts.ComponentTests;

/// <summary>Spec avisos-limite: history lock on reads and writes, export, upgrade requests, storage quota details.</summary>
public sealed class LimitNoticesTests : IAsyncLifetime
{
    private static readonly DateTime Old = DateTime.UtcNow.Date.AddMonths(-6).AddHours(12);
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    /// <summary>History of 3 months: a movement 6 months ago is out of it.</summary>
    public async ValueTask InitializeAsync()
        => await _factory.PublishPlansAsync(1, FreePlan with
        {
            Limits = new Dictionary<string, long?>(FreePlan.Limits) { [Limits.HistoryMonths] = 3, [Limits.AttachmentsStorageMb] = 1 },
        });

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, string Sub, string Debit);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Alimentação");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Supermercado");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });
        return new Budget(accountId, owner, sub.Id, debit.Id);
    }

    private static Task<HttpResponseMessage> PostAsync(Budget b, DateTime date, string name = "CONTINENTE", decimal value = 10)
        => b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", new RegisterFinancialMovementInput
        {
            Date = date, Name = name, Value = value, SubCategoryId = Guid.Parse(b.Sub), PaymentMethodId = Guid.Parse(b.Debit), StatusId = 1,
        }, ComponentTestJson.Options);

    /// <summary>Seeds an old movement straight into the database (the API refuses writes in locked months).</summary>
    private async Task SeedOldAsync(Budget b)
    {
        await _factory.PublishPlansAsync(2, BudgetVsActualTests.Unlimited());
        (await PostAsync(b, Old, "ANTIGO", 55)).EnsureSuccessStatusCode();
        await _factory.PublishPlansAsync(3, FreePlan with
        {
            Limits = new Dictionary<string, long?>(FreePlan.Limits) { [Limits.HistoryMonths] = 3, [Limits.AttachmentsStorageMb] = 1 },
        });
    }

    [Fact]
    public async Task LockedMonths_ReadsReturnNoValues_AndWritesAreRefused()
    {
        var b = await CreateAsync();
        await SeedOldAsync(b);

        var list = await b.Owner.GetStringAsync($"v1/account/{b.AccountId}/financial-movement?year={Old.Year}&month={Old.Month}", TestContext.Current.CancellationToken);
        using (var document = JsonDocument.Parse(list))
        {
            var data = document.RootElement.GetProperty("data");
            data.GetProperty("locked").GetBoolean().Should().BeTrue();
            data.GetProperty("items").GetArrayLength().Should().Be(0);
        }

        var created = await PostAsync(b, Old);
        created.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorAsync(created)).Code.Should().Be(16_100);
        (await PostAsync(b, DateTime.UtcNow.Date.AddHours(12))).EnsureSuccessStatusCode();

        (await b.Owner.PutAsJsonAsync($"v1/account/{b.AccountId}/budget/{Old.Year}", new SaveAnnualBudgetInput
        {
            Version = 0,
            Lines = [new AnnualBudgetLineInput(Guid.Parse(b.Sub), Enumerable.Repeat(100m, 12).ToArray())],
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var budget = await ReadAsync<AnnualBudgetOutput>(await b.Owner.GetAsync($"v1/account/{b.AccountId}/budget/{Old.Year}", TestContext.Current.CancellationToken));
        budget.LockedMonths.Should().Contain(Old.Month);
        budget.Lines.Single().Amounts[Old.Month - 1].Should().Be(0, "values of locked months never leave the server");
    }

    [Fact]
    public async Task Export_HasTheHiddenMovements_AndIsThrottled()
    {
        var b = await CreateAsync();
        await SeedOldAsync(b);

        var export = await ReadAsync<AccountExportOutput>(await b.Owner.PostAsync($"v1/account/{b.AccountId}/export", null, TestContext.Current.CancellationToken));
        var again = await b.Owner.PostAsync($"v1/account/{b.AccountId}/export", null, TestContext.Current.CancellationToken);

        export.Status.Should().Be("ready");
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorAsync(again)).Code.Should().Be(16_101);

        var file = await b.Owner.GetAsync(export.Url!.Replace("/accounts/", string.Empty), TestContext.Current.CancellationToken);
        file.StatusCode.Should().Be(HttpStatusCode.OK);
        using var book = new XLWorkbook(await file.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken));
        book.Worksheet(1).Column(2).CellsUsed().Select(c => c.GetString()).Should().Contain("ANTIGO");
    }

    [Fact]
    public async Task UpgradeRequest_HasAntiflood_TheOwnerCannotAsk_AndGoesThroughTheOutbox()
    {
        var b = await CreateAsync();
        var (member, _) = await Api.AddMemberAsync(b.Owner, b.AccountId, PermissionType.Editor);

        var first = await ReadAsync<UpgradeRequestOutput>(await member.PostAsJsonAsync($"v1/account/{b.AccountId}/upgrade-requests",
            new UpgradeRequestInput("ai_limit", "pro"), ComponentTestJson.Options, TestContext.Current.CancellationToken));
        var second = await ReadAsync<UpgradeRequestOutput>(await member.PostAsJsonAsync($"v1/account/{b.AccountId}/upgrade-requests",
            new UpgradeRequestInput("ai_limit", "pro"), ComponentTestJson.Options, TestContext.Current.CancellationToken));
        var other = await ReadAsync<UpgradeRequestOutput>(await member.PostAsJsonAsync($"v1/account/{b.AccountId}/upgrade-requests",
            new UpgradeRequestInput("storage_limit", "pro"), ComponentTestJson.Options, TestContext.Current.CancellationToken));
        var self = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/upgrade-requests", new UpgradeRequestInput("ai_limit", null),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);

        first.AlreadyRequested.Should().BeFalse();
        second.AlreadyRequested.Should().BeTrue();
        other.AlreadyRequested.Should().BeFalse("the antiflood is per reason");
        self.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorAsync(self)).Code.Should().Be(16_102);

        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        var outbox = await context.Set<Andor.Foundation.Infrastructure.Outbox.OutboxMessage>()
            .Where(x => x.Type.Contains("AccountUpgradeRequestedDomainEvent")).ToListAsync(TestContext.Current.CancellationToken);
        outbox.Should().HaveCount(2);
        outbox.Should().OnlyContain(x => x.TargetQueue == null && (x.Content.Contains("ai_limit") || x.Content.Contains("storage_limit")));
    }

    [Fact]
    public async Task Upload_AboveTheQuota_SaysHowMuchIsUsed()
    {
        var b = await CreateAsync();
        var movement = await ReadAsync<FinancialMovementOutput>(await PostAsync(b, DateTime.UtcNow.Date.AddHours(12)));
        var file = new ByteArrayContent(Enumerable.Repeat((byte)7, 1_600_000).ToArray());
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");

        var response = await b.Owner.PostAsync($"v1/account/{b.AccountId}/financial-movement/{movement.Id}/attachments",
            new MultipartFormDataContent { { file, "file", "grande.pdf" }, { new StringContent("invoice"), "kind" } }, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var (code, inner) = await ErrorAsync(response);
        code.Should().Be(16_062);
        using var details = JsonDocument.Parse(inner!);
        details.RootElement.GetProperty("limitMb").GetInt64().Should().Be(1);
        details.RootElement.GetProperty("fileMb").GetDecimal().Should().Be(1.5m);
    }

    [Fact]
    public async Task Import_RowInALockedMonth_IsAnError()
    {
        var b = await CreateAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"v1/account/{b.AccountId}/financial-movement/import")
        {
            Content = JsonContent.Create(new Andor.Accounts.Contracts.FinancialMovements.Import.ImportMovementsInput
            {
                FileName = "x.xlsx",
                Rows =
                [
                    new() { Line = 2, Date = Old, Name = "VELHO", Value = 10, Type = "expense", SubCategoryId = Guid.Parse(b.Sub), PaymentMethodId = Guid.Parse(b.Debit) },
                ],
            }, options: ComponentTestJson.Options),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await b.Owner.SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        body.Should().Contain("Out of the plan's history");
    }
}
