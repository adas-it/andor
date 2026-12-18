using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.PaymentMethods.Responses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Spec "Lista de Movimentos": list items, filters, summary, trash, history, revert, invoice purchases.</summary>
public sealed class MovementsListTests : IAsyncLifetime
{
    private static readonly DateTime Today = DateTime.UtcNow.Date.AddHours(12);
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner, string Tv, string Internet, string Salary, string Debit, string Card);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var telecom = await CreateCategoryAsync(owner, accountId, "Comunicação");
        var income = await CreateCategoryAsync(owner, accountId, "Renda", MovementType.MoneyDeposit);
        var tv = await CreateSubCategoryAsync(owner, accountId, telecom.Id, "TV a Cabo");
        var internet = await CreateSubCategoryAsync(owner, accountId, telecom.Id, "Internet");
        var salary = await CreateSubCategoryAsync(owner, accountId, income.Id, "Salário");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito automático", Kind = 6 });
        var card = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput
        {
            Name = "Nubank", Kind = 3, ClosingDay = 31, DueDay = 10,
        });
        return new Budget(accountId, owner, tv.Id, internet.Id, salary.Id, debit.Id, card.Id);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, Guid accountId, RegisterFinancialMovementInput input)
        => client.PostAsJsonAsync($"v1/account/{accountId}/financial-movement", input, ComponentTestJson.Options);

    private static RegisterFinancialMovementInput Simple(string name, string sub, string pm, decimal value, int status = 1)
        => new() { Date = Today, Name = name, Value = value, SubCategoryId = Guid.Parse(sub), PaymentMethodId = Guid.Parse(pm), StatusId = status };

    private static async Task<(List<FinancialMovementOutput> Items, MovementsSummaryOutput Summary)> ListAsync(HttpClient client, Guid accountId,
        string query = "")
    {
        var body = await client.GetStringAsync($"v1/account/{accountId}/financial-movement?year={Today.Year}&month={Today.Month}{query}");
        using var document = JsonDocument.Parse(body);
        var data = document.RootElement.GetProperty("data");
        var items = JsonSerializer.Deserialize<List<FinancialMovementOutput>>(data.GetProperty("items").GetRawText(), ComponentTestJson.Options)!;
        var summary = JsonSerializer.Deserialize<MovementsSummaryOutput>(data.GetProperty("summary").GetRawText(), ComponentTestJson.Options)!;
        return (items, summary);
    }

    [Fact]
    public async Task Post_WithName_ComesBackWithAuthorAndOrigin()
    {
        var b = await CreateAsync();
        b.Owner.DefaultRequestHeaders.Add("X-Client", "mobile");

        var created = await ReadAsync<FinancialMovementOutput>(await PostAsync(b.Owner, b.AccountId, Simple("MERCADONA", b.Tv, b.Debit, 84.48m)));

        created.Name.Should().Be("MERCADONA");
        created.Origin.Should().Be("mobile");
        created.Kind.Should().Be("expense");
        created.StatusCode.Should().Be("realized");
        created.CreatedBy.Should().NotBeNull();
        created.Category!.Name.Should().Be("Comunicação");
    }

    [Fact]
    public async Task OldBody_WithoutName_UsesTheDescription()
    {
        var b = await CreateAsync();
        var input = Simple("", b.Tv, b.Debit, 10) with { Name = null, Description = "Padaria" };

        var created = await ReadAsync<FinancialMovementOutput>(await PostAsync(b.Owner, b.AccountId, input));

        created.Name.Should().Be("Padaria");
    }

    [Fact]
    public async Task Split_IsListedWithItsLines_AndCategorySummaryCountsByLine()
    {
        var b = await CreateAsync();
        var split = new RegisterFinancialMovementInput
        {
            Date = Today, Name = "MEO", Value = 95, PaymentMethodId = Guid.Parse(b.Debit), StatusId = 1,
            Lines = [new MovementLineInput(Guid.Parse(b.Tv), 25), new MovementLineInput(Guid.Parse(b.Internet), 70)],
        };
        (await PostAsync(b.Owner, b.AccountId, split)).EnsureSuccessStatusCode();

        var (items, _) = await ListAsync(b.Owner, b.AccountId);
        var meo = items.Single(x => x.Name == "MEO");
        meo.Split!.Count.Should().Be(2);
        meo.SubCategory.Should().BeNull();

        var summary = await b.Owner.GetStringAsync($"v1/account/{b.AccountId}/financial-summary?year={Today.Year}&month={Today.Month}", TestContext.Current.CancellationToken);
        summary.Should().Contain(b.Tv).And.Contain(b.Internet);
    }

    [Fact]
    public async Task Summary_LeavesInvoicePaymentsOutOfExpenses_AndSplitsBalanceFromCard()
    {
        var b = await CreateAsync();
        var invoicePayment = await SeedInvoicePaymentAsync(b.AccountId, b.Owner);
        (await PostAsync(b.Owner, b.AccountId, Simple("FEIRA", b.Tv, b.Card, 73.80m))).EnsureSuccessStatusCode();
        (await PostAsync(b.Owner, b.AccountId, Simple("NET", b.Internet, b.Debit, 30))).EnsureSuccessStatusCode();
        (await PostAsync(b.Owner, b.AccountId, Simple("SALÁRIO", b.Salary, b.Debit, 1000))).EnsureSuccessStatusCode();
        var payment = await PostAsync(b.Owner, b.AccountId, new RegisterFinancialMovementInput
        {
            Date = Today, Name = "PAGAMENTO FATURA", Value = 73.80m, PaymentMethodId = invoicePayment, StatusId = 1,
            InvoiceCardId = Guid.Parse(b.Card), Invoice = new MovementInvoiceInput(Today.Year, Today.Month),
        });
        var paymentOutput = await ReadAsync<FinancialMovementOutput>(payment);

        var (items, summary) = await ListAsync(b.Owner, b.AccountId);

        summary.Month.Expenses.Should().Be(103.80m);
        summary.Month.Income.Should().Be(1000);
        summary.Filtered.Invoice.Should().Be(73.80m);
        summary.Filtered.Balance.Should().Be(1000 - 30 - 73.80m);
        items.Single(x => x.IsInvoicePayment).InvoicePurchaseCount.Should().Be(1);

        var purchases = await ReadAsync<List<InvoicePurchaseOutput>>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/{paymentOutput.Id}/invoice-purchases", TestContext.Current.CancellationToken));
        purchases.Should().ContainSingle().Which.Name.Should().Be("FEIRA");

        (await ListAsync(b.Owner, b.AccountId, "&payment=card")).Items.Should().ContainSingle(x => x.Name == "FEIRA");
        (await ListAsync(b.Owner, b.AccountId, "&payment=account")).Items.Select(x => x.Name).Should().BeEquivalentTo(["NET", "SALÁRIO"]);
        (await ListAsync(b.Owner, b.AccountId, "&search=sal")).Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Trash_DeleteRestore_AndAuditFilters()
    {
        var b = await CreateAsync();
        var created = await ReadAsync<FinancialMovementOutput>(await PostAsync(b.Owner, b.AccountId, Simple("NET", b.Internet, b.Debit, 30)));

        var deleted = await ReadAsync<FinancialMovementOutput>(await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}", TestContext.Current.CancellationToken));
        deleted.DeletedAt.Should().NotBeNull();
        deleted.PurgeAt.Should().NotBeNull();

        var (live, summary) = await ListAsync(b.Owner, b.AccountId);
        live.Should().BeEmpty();
        summary.AuditCounts.Deleted.Should().Be(1);
        summary.Month.Expenses.Should().Be(0);
        (await ListAsync(b.Owner, b.AccountId, "&audit=deleted")).Items.Should().ContainSingle();

        (await b.Owner.PostAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}/restore", null, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await ListAsync(b.Owner, b.AccountId)).Items.Should().ContainSingle();
    }

    [Fact]
    public async Task MoreFilters_NarrowTheMonthByDayValueCategoryAndPaymentMethod()
    {
        var b = await CreateAsync();
        var first = new DateTime(Today.Year, Today.Month, 1, 12, 0, 0, DateTimeKind.Utc);
        var last = first.AddMonths(1).AddDays(-1);
        (await PostAsync(b.Owner, b.AccountId, Simple("TV", b.Tv, b.Debit, 50) with { Date = first })).EnsureSuccessStatusCode();
        (await PostAsync(b.Owner, b.AccountId, Simple("NET", b.Internet, b.Debit, 120) with { Date = last })).EnsureSuccessStatusCode();
        (await PostAsync(b.Owner, b.AccountId, Simple("SALARIO", b.Salary, b.Card, 900) with { Date = last })).EnsureSuccessStatusCode();
        static IEnumerable<string> Names(IEnumerable<FinancialMovementOutput> items) => items.Select(x => x.Name);
        var firstDay = DateOnly.FromDateTime(first);
        var lastDay = DateOnly.FromDateTime(last);

        Names((await ListAsync(b.Owner, b.AccountId, $"&dateFrom={lastDay:yyyy-MM-dd}")).Items).Should().BeEquivalentTo("NET", "SALARIO");
        Names((await ListAsync(b.Owner, b.AccountId, $"&dateTo={firstDay:yyyy-MM-dd}")).Items).Should().BeEquivalentTo("TV");
        Names((await ListAsync(b.Owner, b.AccountId, "&minValue=100&maxValue=500")).Items).Should().BeEquivalentTo("NET");
        Names((await ListAsync(b.Owner, b.AccountId, $"&card={b.Debit}")).Items).Should().BeEquivalentTo("TV", "NET");
        Names((await ListAsync(b.Owner, b.AccountId, $"&subCategory={b.Salary}")).Items).Should().BeEquivalentTo("SALARIO");
        // all together
        Names((await ListAsync(b.Owner, b.AccountId, $"&dateFrom={lastDay:yyyy-MM-dd}&minValue=100&card={b.Debit}")).Items).Should().BeEquivalentTo("NET");
    }

    [Fact]
    public async Task History_InOrder_ThenRevertTheOtherMembersEdit()
    {
        var b = await CreateAsync();
        var (editor, _) = await Api.AddMemberAsync(b.Owner, b.AccountId, PermissionType.Editor);
        var created = await ReadAsync<FinancialMovementOutput>(await PostAsync(b.Owner, b.AccountId, Simple("NET", b.Internet, b.Debit, 30)));
        var edit = Simple("NET FIBRA", b.Internet, b.Debit, 45);
        (await editor.PutAsJsonAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}", edit, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();

        var (items, summary) = await ListAsync(b.Owner, b.AccountId);
        items.Single().EditedByOther.Should().BeTrue();
        summary.AuditCounts.EditedByOthers.Should().Be(1);

        var history = await ReadAsync<List<MovementHistoryEventOutput>>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}/history", TestContext.Current.CancellationToken));
        history.Select(x => x.Action).Should().Equal("edited", "created");
        history[0].Diffs.Select(d => d.Field).Should().Contain(["value", "name"]);
        history[0].CanRevert.Should().BeTrue();

        var reverted = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsync(
            $"v1/account/{b.AccountId}/financial-movement/{created.Id}/history/{history[0].Id}/revert", null, TestContext.Current.CancellationToken));
        reverted.Value.Should().Be(30);
        reverted.Name.Should().Be("NET");

        var again = await b.Owner.PostAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}/history/{history[0].Id}/revert", null, TestContext.Current.CancellationToken);
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var after = await ReadAsync<List<MovementHistoryEventOutput>>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}/history", TestContext.Current.CancellationToken));
        after[0].Action.Should().Be("reverted");
        after.Should().NotContain(x => x.CanRevert);
        (await OutboxHasAsync("AccountFinancialMovementEditedDomainEvent")).Should().BeTrue();
    }

    [Fact]
    public async Task Viewer_CannotEditRestoreOrRevert()
    {
        var b = await CreateAsync();
        var (viewer, _) = await Api.AddMemberAsync(b.Owner, b.AccountId, PermissionType.Viewer);
        var created = await ReadAsync<FinancialMovementOutput>(await PostAsync(b.Owner, b.AccountId, Simple("NET", b.Internet, b.Debit, 30)));

        (await viewer.PutAsJsonAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}", Simple("X", b.Internet, b.Debit, 1),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PostAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}/restore", null, TestContext.Current.CancellationToken)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PostAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}/history/{Guid.NewGuid()}/revert", null, TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var history = await ReadAsync<List<MovementHistoryEventOutput>>(
            await viewer.GetAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}/history", TestContext.Current.CancellationToken));
        history.Should().NotContain(x => x.CanRevert);
    }

    [Fact]
    public async Task OtherAccount_CannotSeeTheMovements()
    {
        var b = await CreateAsync();
        var (_, outsider, _) = await Api.CreateBudgetAsync();

        (await outsider.GetAsync($"v1/account/{b.AccountId}/financial-movement", TestContext.Current.CancellationToken)).StatusCode
            .Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task DeactivatedMethod_IsRejectedForNewMovements()
    {
        var b = await CreateAsync();
        (await b.Owner.PatchAsJsonAsync($"v1/account/{b.AccountId}/payment-method/{b.Debit}/active", new SetPaymentMethodActiveInput(false),
            ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var response = await PostAsync(b.Owner, b.AccountId, Simple("NET", b.Internet, b.Debit, 30));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private static MultipartFormDataContent FileContent(string contentType, string fileName, string kind, int size = 2048)
    {
        var file = new ByteArrayContent(Enumerable.Repeat((byte)7, size).ToArray());
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", fileName }, { new StringContent(kind), "kind" } };
    }

    [Fact]
    public async Task Attachment_ReceiptRealizesTheMovement_DownloadsAndRemoves()
    {
        var b = await CreateAsync();
        var created = await ReadAsync<FinancialMovementOutput>(await PostAsync(b.Owner, b.AccountId, Simple("NET", b.Internet, b.Debit, 30, 2)));
        created.StatusCode.Should().NotBe("realized");
        var url = $"v1/account/{b.AccountId}/financial-movement/{created.Id}/attachments";

        var withReceipt = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsync(url, FileContent("application/pdf", "recibo.pdf", "receipt"), TestContext.Current.CancellationToken));

        var attachment = withReceipt.Attachments.Should().ContainSingle().Subject;
        attachment.Kind.Should().Be("receipt");
        attachment.FileName.Should().Be("recibo.pdf");

        // Receipt realization is handled asynchronously by ReceiptAttachmentRealizer consuming AccountMovementAttachmentAddedDomainEvent.
        FinancialMovementOutput realized = withReceipt;
        for (var attempt = 0; attempt < 30 && realized.StatusCode != "realized"; attempt++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
            realized = await ReadAsync<FinancialMovementOutput>(
                await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}", TestContext.Current.CancellationToken));
        }

        realized.StatusCode.Should().Be("realized");

        var download = await b.Owner.GetAsync($"{url}/{attachment.Id}", TestContext.Current.CancellationToken);
        download.StatusCode.Should().Be(HttpStatusCode.OK);
        (await download.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).Length.Should().Be(2048);

        var history = await ReadAsync<List<MovementHistoryEventOutput>>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}/history", TestContext.Current.CancellationToken));
        history.Select(x => x.Action).Should().Contain(["attachment_added", "status_changed"]);

        var removed = await ReadAsync<FinancialMovementOutput>(await b.Owner.DeleteAsync($"{url}/{attachment.Id}", TestContext.Current.CancellationToken));
        removed.Attachments.Should().BeEmpty();
        (await b.Owner.GetAsync($"{url}/{attachment.Id}", TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Attachment_WrongTypeOrTooBig_IsRejected()
    {
        var b = await CreateAsync();
        var created = await ReadAsync<FinancialMovementOutput>(await PostAsync(b.Owner, b.AccountId, Simple("NET", b.Internet, b.Debit, 30)));
        var url = $"v1/account/{b.AccountId}/financial-movement/{created.Id}/attachments";

        (await b.Owner.PostAsync(url, FileContent("application/zip", "x.zip", "other"), TestContext.Current.CancellationToken)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.Owner.PostAsync(url, FileContent("image/png", "big.png", "invoice", 10 * 1024 * 1024 + 1), TestContext.Current.CancellationToken)).StatusCode
            .Should().NotBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Purge_RemovesMovementsDeletedMoreThan30DaysAgo()
    {
        var b = await CreateAsync();
        var old = await ReadAsync<FinancialMovementOutput>(await PostAsync(b.Owner, b.AccountId, Simple("OLD", b.Internet, b.Debit, 30)));
        var recent = await ReadAsync<FinancialMovementOutput>(await PostAsync(b.Owner, b.AccountId, Simple("RECENT", b.Internet, b.Debit, 30)));
        (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/financial-movement/{old.Id}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/financial-movement/{recent.Id}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var scopes = _factory.Services.GetRequiredService<IServiceScopeFactory>();
        using (var scope = scopes.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
            var movement = await context.Set<Andor.Accounts.Domain.FinancialMovements.FinancialMovement>().IgnoreQueryFilters()
                .SingleAsync(x => x.Name == "OLD", TestContext.Current.CancellationToken);
            context.Entry(movement).Property(x => x.DeletedAt).CurrentValue = DateTime.UtcNow.AddDays(-31);
            _ = await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var job = new Andor.Accounts.Infrastructure.FinancialMovementPurgeJob(scopes,
            _factory.Services.GetRequiredService<Andor.Accounts.Application.Movements.IAttachmentStorage>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Andor.Accounts.Infrastructure.FinancialMovementPurgeJob>.Instance);

        (await job.PurgeAsync(DateTime.UtcNow, CancellationToken.None)).Should().Be(1);

        var (deleted, _) = await ListAsync(b.Owner, b.AccountId, "&audit=deleted");
        deleted.Select(x => x.Name).Should().Equal("RECENT");
    }

    private async Task<Guid> SeedInvoicePaymentAsync(Guid accountId, HttpClient owner)
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
            if (!await context.Set<PaymentMethod>().AnyAsync(x => x.Kind == PaymentMethodKind.InvoicePayment))
            {
                var (_, template) = PaymentMethod.New(PaymentMethodId.New(), "payment_method_invoice_payment", Description.Empty,
                    PaymentMethodKind.InvoicePayment, null);
                _ = context.Set<PaymentMethod>().Add(template!);
                _ = await context.SaveChangesAsync();
            }
        }

        (await owner.PostAsync($"v1/account/{accountId}/seed", null)).EnsureSuccessStatusCode();
        var methods = await AccountsTestApi.ListAsync<PaymentMethodOutput>(owner, $"v1/account/{accountId}/payment-method");
        return Guid.Parse(methods.Single(x => x.Kind == 9).Id);
    }

    private async Task<bool> OutboxHasAsync(string eventName)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        return await context.Set<Andor.Foundation.Infrastructure.Outbox.OutboxMessage>().AnyAsync(x => x.Type.Contains(eventName));
    }
}
