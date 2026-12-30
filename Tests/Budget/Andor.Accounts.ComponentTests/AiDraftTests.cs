using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Net.Http.Json;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.Authorizations.Domain.Entitlements;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Fixed answers by file name; resolves names to the ids the account context gave it.</summary>
public sealed class FakeDocumentExtractor : IDocumentExtractor
{
    public bool Configured { get; set; } = true;
    public int Calls { get; private set; }

    public bool IsConfigured => Configured;

    public Task<ExtractionResult> ExtractAsync(DocumentFile file, ExtractionContext context, CancellationToken cancellationToken)
    {
        Calls++;
        string? Sub(string name) => context.SubCategories.FirstOrDefault(s => s.Name == name)?.Id.ToString();
        string? Method(string name) => context.PaymentMethods.FirstOrDefault(m => m.Name == name)?.Id.ToString();
        var today = context.Today;
        var sure = new ProposedConfidence { Amount = 0.98, Name = 0.95, Date = 0.9, Category = 0.9, PaymentMethod = 0.9 };
        var meo = new ProposedMovement
        {
            DocumentType = "invoice", Type = "expense", Name = "MEO", Amount = 95, Currency = context.Currency,
            IssueDate = today.AddDays(-3).ToString("yyyy-MM-dd"), DueDate = today.AddDays(7).ToString("yyyy-MM-dd"),
            Description = "Fatura nº FT 2026/091842", PaymentMethodId = Method("Débito automático"),
            Lines = [new() { Label = "TV", SubCategoryId = Sub("TV a Cabo"), Amount = 25 }, new() { Label = "Net", SubCategoryId = Sub("Internet"), Amount = 70 }],
            RepeatMonthly = true, Confidence = sure,
        };

        ProposedMovement? proposal = Path.GetFileNameWithoutExtension(file.FileName) switch
        {
            "meo" => meo,
            "bad-lines" => meo with { Lines = [meo.Lines![0], meo.Lines[1] with { Amount = 60 }] },
            "card" => new ProposedMovement
            {
                DocumentType = "receipt", Type = "expense", Name = "FEIRA", Amount = 73.8m, Currency = context.Currency,
                IssueDate = today.ToString("yyyy-MM-dd"), PaymentMethodId = Method("Nubank"), SubCategoryId = Sub("TV a Cabo"),
                Confidence = sure,
            },
            // one receipt, two tenders: the debit method pays 165 and the card the rest
            "split-receipt" or "split-mismatch" or "split-other-first" => new ProposedMovement
            {
                DocumentType = "receipt", Type = "expense", Name = "CONTINENTE", Amount = 200m, Currency = context.Currency,
                IssueDate = today.ToString("yyyy-MM-dd"), SubCategoryId = Sub("TV a Cabo"), PaymentMethodId = Method(Path.GetFileNameWithoutExtension(file.FileName) == "split-other-first" ? "Nubank" : "Débito automático"),
                Payments =
                [
                    new ProposedPayment { PaymentMethodId = Method("Débito automático"), Amount = 165m },
                    new ProposedPayment { PaymentMethodId = Method("Nubank"), Amount = Path.GetFileNameWithoutExtension(file.FileName) == "split-mismatch" ? 30m : 35m },
                ],
                Confidence = sure,
            },
            // the document only shows "final 1234": the method is the one of the context with that last4
            "last4-card" => new ProposedMovement
            {
                DocumentType = "receipt", Type = "expense", Name = "CONTINENTE", Amount = 40m, Currency = context.Currency,
                IssueDate = today.ToString("yyyy-MM-dd"), SubCategoryId = Sub("TV a Cabo"),
                PaymentMethodId = context.PaymentMethods.FirstOrDefault(m => m.Last4 == "1234")?.Id.ToString(), Confidence = sure,
            },
            "other-account" => meo with { Lines = null, SubCategoryId = Guid.NewGuid().ToString(), PaymentMethodId = Guid.NewGuid().ToString() },
            // paid with the store's loyalty balance and a card; the promotions are already inside the total
            "store-balance" => new ProposedMovement
            {
                DocumentType = "receipt", Type = "expense", Name = "CONTINENTE", Amount = 23.09m, Currency = context.Currency,
                IssueDate = today.ToString("yyyy-MM-dd"), PaymentMethodId = Method("Nubank"), SubCategoryId = Sub("TV a Cabo"),
                Discount = new ProposedDiscount { Amount = 18.17m, Kind = "store_balance" }, Confidence = sure,
            },
            // two items that are not what the store sells
            "odd-items" => new ProposedMovement
            {
                DocumentType = "receipt", Type = "expense", Name = "MERCADO", Amount = 50m, Currency = context.Currency,
                IssueDate = today.ToString("yyyy-MM-dd"), PaymentMethodId = Method("Débito automático"), SubCategoryId = Sub("TV a Cabo"),
                OddItems = [new() { Label = "PERFUME", Group = "cosmetics", SubCategoryId = Sub("Internet"), Amount = 20m }], Confidence = sure,
            },
            "usd" => meo with { Currency = "USD" },
            "brl" => meo with { Currency = "R$" },
            "unsure" => meo with { Confidence = sure with { Category = 0.3 } },
            "blank" => new ProposedMovement { DocumentType = "other", Type = "expense" },
            "old" => meo with { IssueDate = "2019-01-01", DueDate = "2019-01-10" },
            _ => null,
        };

        return Task.FromResult(proposal is null
            ? ExtractionResult.Failed(ExtractionStatus.Unavailable, "fake")
            : new ExtractionResult(ExtractionStatus.Ok, proposal, 1200, 300, "fake"));
    }
}

public sealed class AiDraftTests : IAsyncLifetime
{
    private static readonly PlanSnapshotInput AiPlan = FreePlan with
    {
        Limits = new Dictionary<string, long?>(FreePlan.Limits) { [EntitlementCatalog.Limits.AiImportsMonthly] = 3 },
    };

    private readonly AccountsApiFactory _factory = new();
    private readonly FakeDocumentExtractor _extractor = new();

    public AiDraftTests() => _factory.TestServices = services =>
    {
        services.RemoveAll<IDocumentExtractor>();
        _ = services.AddSingleton<IDocumentExtractor>(_extractor);
    };

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, AiPlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Budget(Guid AccountId, HttpClient Owner);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var telecom = await CreateCategoryAsync(owner, accountId, "Comunicação");
        _ = await CreateSubCategoryAsync(owner, accountId, telecom.Id, "TV a Cabo");
        _ = await CreateSubCategoryAsync(owner, accountId, telecom.Id, "Internet");
        _ = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito automático", Kind = 6 });
        _ = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Nubank", Kind = 3, ClosingDay = 31, DueDay = 10 });
        return new Budget(accountId, owner);
    }

    private static MultipartFormDataContent File(string name, string contentType = "application/pdf", byte[]? bytes = null)
    {
        var content = new ByteArrayContent(bytes ?? System.Text.Encoding.ASCII.GetBytes($"%PDF-1.4 {name} {Guid.NewGuid()} /Type /Page"));
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { content, "file", name } };
    }

    private static Task<HttpResponseMessage> DraftAsync(Budget b, MultipartFormDataContent file)
        => b.Owner.PostAsync($"v1/account/{b.AccountId}/financial-movement/ai-draft", file);

    private static async Task<int> ErrorCodeAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        return (await ErrorAsync(response)).Code;
    }

    [Fact]
    public async Task AReceiptPaidWithTwoMethods_ProposesTheSplit_OnlyWhenTheAmountsAddUp()
    {
        var b = await CreateAsync();

        var split = (await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("split-receipt.pdf")))).Draft;
        var mismatch = (await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("split-mismatch.pdf")))).Draft;

        split.Payments!.Select(p => (p.PaymentMethod.Name, p.Value)).Should().Equal(("Débito automático", 165m), ("Nubank", 35m));
        split.PaymentMethod!.Name.Should().Be("Débito automático");
        split.AiFields.Should().Contain("payments");
        mismatch.Payments.Should().BeNull();
        mismatch.PaymentMethod!.Name.Should().Be("Débito automático");

        // the first payment is not the method the date and invoice were read for: no split
        var other = (await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("split-other-first.pdf")))).Draft;
        other.Payments.Should().BeNull();
        other.PaymentMethod!.Name.Should().Be("Nubank");
        split.AiFields.Count(f => f == "paymentMethod").Should().Be(1);
    }

    [Fact]
    public async Task TheCardIsRecognizedByItsLast4()
    {
        var b = await CreateAsync();
        _ = await CreatePaymentMethodAsync(b.Owner, b.AccountId, new CreatePaymentMethodInput
        {
            Name = "Visa do trabalho", Kind = 3, ClosingDay = 10, DueDay = 20, Last4 = "1234",
        });

        var result = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("last4-card.pdf")));

        result.Draft.PaymentMethod!.Name.Should().Be("Visa do trabalho");
    }

    [Fact]
    public async Task Invoice_DueLater_IsPlannedOnTheDueDate_WithItsSplit()
    {
        var b = await CreateAsync();

        var result = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf")));

        var draft = result.Draft;
        draft.Name.Should().Be("MEO");
        draft.Value.Should().Be(95);
        draft.Status.Should().Be("planned");
        DateOnly.FromDateTime(draft.Date!.Value).Should().Be(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7));
        draft.Lines!.Select(l => l.SubCategory?.Name).Should().Equal("TV a Cabo", "Internet");
        draft.SubCategory.Should().BeNull();
        draft.PaymentMethod!.Name.Should().Be("Débito automático");
        draft.RepeatMonthly.Should().BeTrue();
        draft.AiFields.Should().Contain(["value", "name", "date", "lines", "paymentMethod", "repeatMonthly"]);
        result.Usage.Should().Be(new AiUsageOutput(1, 3));
        result.FromCache.Should().BeFalse();
    }

    [Fact]
    public async Task Validation_LinesThatDontAddUp_ForeignIds_Currency_LowConfidence_OldDates()
    {
        var b = await CreateAsync();

        var badLines = (await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("bad-lines.pdf"))));
        badLines.Draft.Lines.Should().BeNull();
        badLines.Draft.SubCategory!.Name.Should().Be("TV a Cabo");
        badLines.Warnings.Should().Contain(MovementDraftBuilder.Warnings.LinesDiscarded);

        var foreign = (await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("other-account.pdf")))).Draft;
        foreign.SubCategory.Should().BeNull();
        foreign.PaymentMethod.Should().BeNull();

        (await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("usd.pdf")))).Warnings
            .Should().Contain(MovementDraftBuilder.Warnings.CurrencyMismatch);
    }

    [Fact]
    public async Task AReceiptPaidWithStoreBalance_ProposesTheDiscount_AndThePriceOnTheReceipt()
    {
        var b = await CreateAsync();

        var draft = (await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("store-balance.pdf")))).Draft;

        draft.Value.Should().Be(23.09m);
        draft.Discount.Should().Be(new DraftDiscountOutput(18.17m, "store_balance"));
        draft.GrossValue.Should().Be(41.26m);
        draft.AiFields.Should().Contain("discount");
    }

    [Fact]
    public async Task LowConfidence_AndOldDates_AreLeftEmpty()
    {
        var b = await CreateAsync();

        var unsure = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("unsure.pdf")));
        unsure.Draft.Lines.Should().BeNull();
        unsure.Draft.SubCategory.Should().BeNull();
        unsure.Warnings.Should().Contain(MovementDraftBuilder.Warnings.LowConfidenceCategory);

        var old = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("old.pdf")));
        old.Draft.Date.Should().BeNull();
        old.Warnings.Should().Contain(MovementDraftBuilder.Warnings.DateDiscarded);
    }

    [Fact]
    public async Task CardReceipt_StatusFromTheDate_InvoiceByTheClosingDay()
    {
        var b = await CreateAsync();

        var draft = (await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("card.pdf")))).Draft;

        draft.PaymentMethod!.Kind.Should().Be(3);
        draft.Status.Should().Be("realized");
        draft.Invoice.Should().Be(new DraftInvoiceOutput(DateTime.UtcNow.Year, DateTime.UtcNow.Month));
        draft.AiFields.Should().Contain("invoice").And.NotContain("status");
    }

    [Fact]
    public async Task SameFile_ComesFromTheCache_WithoutQuota_AndQuotaBlocksOnlyNewCalls()
    {
        var b = await CreateAsync();
        var bytes = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 same file /Type /Page");

        var first = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf", bytes: bytes)));
        var again = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf", bytes: bytes)));
        again.FromCache.Should().BeTrue();
        again.DraftId.Should().Be(first.DraftId);
        _extractor.Calls.Should().Be(1);

        (await DraftAsync(b, File("down.pdf"))).StatusCode.Should().Be(HttpStatusCode.BadRequest); // failure: no quota
        _ = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf")));
        _ = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf")));

        (await ErrorCodeAsync(await DraftAsync(b, File("meo.pdf")))).Should().Be(16_068);
        (await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf", bytes: bytes)))).FromCache.Should().BeTrue();

        var status = await ReadAsync<AiStatusOutput>(await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/ai-draft/status", TestContext.Current.CancellationToken));
        status.Should().Be(new AiStatusOutput(true, 3, 3));
    }

    [Fact]
    public async Task TheRulesOfTheAccount_ShapeTheDraft_AndCanBeIgnoredOnce_WithoutTheAi()
    {
        var b = await CreateAsync();
        var bytes = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 ruled /Type /Page");
        var plain = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf", bytes: bytes)));
        (await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/assistant/rules",
            new Andor.Accounts.Contracts.Assistant.DocumentRuleInput { Kind = "single_line", Supplier = "MEO" }, ComponentTestJson.Options,
            TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        // the same file: the new rule counts without a new call
        var ruled = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf", bytes: bytes)));
        var ignored = await ReadAsync<AiDraftOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/ai-draft/{ruled.DraftId}/rebuild",
            new AiDraftRebuildInput([ruled.AppliedRules![0].Id]), ComponentTestJson.Options, TestContext.Current.CancellationToken));

        plain.Draft.Lines.Should().HaveCount(2);
        ruled.Draft.Lines.Should().BeNull();
        ruled.Draft.Value.Should().Be(95);
        ruled.AppliedRules.Should().ContainSingle().Which.Kind.Should().Be("single_line");
        ignored.Draft.Lines.Should().HaveCount(2);
        _extractor.Calls.Should().Be(1);
    }

    [Fact]
    public async Task ItemsOutOfPlace_AreAskedAbout_UntilARuleAnswers_WithoutTheAi()
    {
        var b = await CreateAsync();
        var bytes = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 odd /Type /Page");
        Task<AiDraftOutput> Draft() => DraftOf(b, bytes);
        async Task<Andor.Accounts.Contracts.Assistant.DocumentRuleOutput> Rule(Guid? subCategory, string group = "Cosmetics")
            => await ReadAsync<Andor.Accounts.Contracts.Assistant.DocumentRuleOutput>(await RuleAsync(b, group, subCategory));

        var asked = await Draft();
        var again = await Draft();
        var silent = await Rule(null);
        var quiet = await Draft();
        var always = await Rule(Guid.Parse(asked.Question!.SubCategory!.Id));
        var ruled = await Draft();
        var ignored = await ReadAsync<AiDraftOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/ai-draft/{ruled.DraftId}/rebuild",
            new AiDraftRebuildInput([always.Id]), ComponentTestJson.Options, TestContext.Current.CancellationToken));

        asked.Question.Value.Should().Be(20);
        asked.Question.Items.Should().ContainSingle().Which.Label.Should().Be("PERFUME");
        again.Question.Should().BeEquivalentTo(asked.Question, "the kept reading asks the same");
        quiet.Question.Should().BeNull();
        quiet.AppliedRules.Should().BeEmpty();
        always.Id.Should().Be(silent.Id, "a rule about the same group is replaced");
        always.Match.Should().Be("cosmetics");
        always.Supplier.Should().BeEmpty();
        ruled.Question.Should().BeNull();
        ruled.Draft.Lines!.Select(l => l.Value).Should().Equal(30, 20);
        ruled.AppliedRules.Should().ContainSingle().Which.Match.Should().Be("cosmetics");
        ignored.Question.Should().NotBeNull();
        _extractor.Calls.Should().Be(1);
        (await ErrorCodeAsync(await RuleAsync(b, "tyres", null))).Should().Be(16_212);
        (await ErrorCodeAsync(await RuleAsync(b, "toys", Guid.NewGuid()))).Should().Be(16_212);
    }

    private static async Task<AiDraftOutput> DraftOf(Budget b, byte[] bytes)
        => await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("odd-items.pdf", bytes: bytes)));

    private static Task<HttpResponseMessage> RuleAsync(Budget b, string group, Guid? subCategory)
        => b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/assistant/rules",
            new Andor.Accounts.Contracts.Assistant.DocumentRuleInput
            {
                Kind = "item_group", Match = group, SubCategoryId = subCategory, Supplier = "not kept",
            }, ComponentTestJson.Options, TestContext.Current.CancellationToken);

    [Fact]
    public async Task ADocumentInTheCurrencyOfTheAccount_IsNotSaidToBeInAnother()
    {
        var b = await CreateAsync();
        var bytes = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 same currency /Type /Page");

        var read = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("brl.pdf", bytes: bytes)));
        var again = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("brl.pdf", bytes: bytes)));
        var rebuilt = await ReadAsync<AiDraftOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/ai-draft/{read.DraftId}/rebuild",
            new AiDraftRebuildInput([]), ComponentTestJson.Options, TestContext.Current.CancellationToken));

        foreach (var output in new[] { read, again, rebuilt })
        {
            output.Draft.Currency.Should().Be("BRL");
            output.Warnings.Should().NotContain(MovementDraftBuilder.Warnings.CurrencyMismatch);
        }
    }

    [Fact]
    public async Task OncePlansHaveCredits_TheyReplaceTheNumberOfImports()
    {
        await _factory.PublishPlansAsync(2, FreePlan with
        {
            Limits = new Dictionary<string, long?>(FreePlan.Limits)
            {
                [EntitlementCatalog.Limits.AiImportsMonthly] = 0, [EntitlementCatalog.Limits.AiCreditsMonthly] = 2,
            },
        });
        var b = await CreateAsync();

        _ = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf")));
        _ = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf")));

        (await ErrorCodeAsync(await DraftAsync(b, File("meo.pdf")))).Should().Be(16_207);
        _extractor.Calls.Should().Be(2);
    }

    [Fact]
    public async Task UnlimitedPlan_NeverBlocks()
    {
        await _factory.PublishPlansAsync(2, FreePlan with
        {
            Limits = new Dictionary<string, long?>(FreePlan.Limits) { [EntitlementCatalog.Limits.AiImportsMonthly] = null },
        });
        var b = await CreateAsync();

        for (var i = 0; i < 4; i++)
        {
            (await DraftAsync(b, File("meo.pdf"))).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var status = await ReadAsync<AiStatusOutput>(await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/ai-draft/status", TestContext.Current.CancellationToken));
        status.Limit.Should().BeNull();
    }

    [Fact]
    public async Task File_TypeSizePagesAndErrors()
    {
        var b = await CreateAsync();

        (await ErrorCodeAsync(await DraftAsync(b, File("x.heic", "image/heic")))).Should().Be(16_066);
        (await ErrorCodeAsync(await DraftAsync(b, File("big.pdf", bytes: new byte[10 * 1024 * 1024 + 1])))).Should().Be(16_066);
        var pages = System.Text.Encoding.ASCII.GetBytes("%PDF " + string.Concat(Enumerable.Repeat("/Type /Page ", 11)) + "/Type /Pages");
        (await ErrorCodeAsync(await DraftAsync(b, File("long.pdf", bytes: pages)))).Should().Be(16_067);
        (await ErrorCodeAsync(await DraftAsync(b, File("blank.pdf")))).Should().Be(16_071);
        (await ErrorCodeAsync(await DraftAsync(b, File("down.pdf")))).Should().Be(16_070);
        (await DraftAsync(b, File("photo.webp", "image/webp", [1, 2, 3]))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task WithoutKey_NotConfigured()
    {
        var b = await CreateAsync();
        _extractor.Configured = false;

        (await ErrorCodeAsync(await DraftAsync(b, File("meo.pdf")))).Should().Be(16_069);
        var status = await ReadAsync<AiStatusOutput>(await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/ai-draft/status", TestContext.Current.CancellationToken));
        status.Enabled.Should().BeFalse();
    }

    [Fact]
    public async Task SavingWithTheDraft_AttachesTheFile_WithAiOrigin_ThenTheDraftIsGone()
    {
        var b = await CreateAsync();
        var result = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf")));
        var d = result.Draft;
        var input = new RegisterFinancialMovementInput
        {
            Date = d.Date!.Value, Name = d.Name, Value = d.Value!.Value, PaymentMethodId = Guid.Parse(d.PaymentMethod!.Id), StatusId = 2,
            Lines = d.Lines!.Select(l => new MovementLineInput(Guid.Parse(l.SubCategory?.Id ?? throw new InvalidOperationException("The draft line has no subcategory.")), l.Value)).ToList(),
            DraftId = Guid.Parse(result.DraftId),
        };

        var created = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement", input, ComponentTestJson.Options, TestContext.Current.CancellationToken));

        created.Origin.Should().Be("pdf_import_ai");
        created.OriginDetail.Should().Be("meo.pdf");
        created.Attachments.Should().ContainSingle().Which.Kind.Should().Be("invoice");
        (await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/{created.Id}/attachments/{created.Attachments[0].Id}", TestContext.Current.CancellationToken))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var again = await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement", input, ComponentTestJson.Options, TestContext.Current.CancellationToken);
        (await ErrorCodeAsync(again)).Should().Be(16_072);
    }

    [Theory]
    [InlineData("receipt", "receipt")]
    [InlineData("Invoice", "invoice")]
    public async Task SavingWithTheDraft_TheAttachmentGoesWhereThePersonPutIt(string chosen, string expected)
    {
        var b = await CreateAsync();
        var result = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf")));
        var d = result.Draft;
        var input = new RegisterFinancialMovementInput
        {
            Date = d.Date!.Value, Name = d.Name, Value = d.Value!.Value, PaymentMethodId = Guid.Parse(d.PaymentMethod!.Id), StatusId = 2,
            Lines = d.Lines!.Select(l => new MovementLineInput(Guid.Parse(l.SubCategory!.Id!), l.Value)).ToList(),
            DraftId = Guid.Parse(result.DraftId),
            DraftAttachmentKind = chosen,
        };

        var created = await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement", input, ComponentTestJson.Options, TestContext.Current.CancellationToken));

        created.Attachments.Should().ContainSingle().Which.Kind.Should().Be(expected);
    }

    [Fact]
    public async Task Discard_AndCleanupJob_RemoveTheDrafts()
    {
        var b = await CreateAsync();
        var kept = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf")));
        var discarded = await ReadAsync<AiDraftOutput>(await DraftAsync(b, File("meo.pdf")));

        (await b.Owner.DeleteAsync($"v1/account/{b.AccountId}/financial-movement/ai-draft/{discarded.DraftId}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var scopes = _factory.Services.GetRequiredService<IServiceScopeFactory>();
        var job = new Andor.Accounts.Infrastructure.Ai.AiDraftCleanupJob(scopes,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Andor.Accounts.Infrastructure.Ai.AiDraftCleanupJob>.Instance);
        (await job.CleanAsync(DateTime.UtcNow, CancellationToken.None)).Should().Be(0);
        (await job.CleanAsync(DateTime.UtcNow.AddHours(25), CancellationToken.None)).Should().Be(1);

        using var scope = scopes.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        (await context.Set<AiDraft>().AnyAsync(x => x.Id == Guid.Parse(kept.DraftId), TestContext.Current.CancellationToken)).Should().BeFalse();
        (await context.Set<AiUsage>().SumAsync(x => x.Count, TestContext.Current.CancellationToken)).Should().Be(2);
    }
}
