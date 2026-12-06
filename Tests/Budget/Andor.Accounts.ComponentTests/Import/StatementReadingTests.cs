using System.Net;
using System.Net.Http.Headers;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Authorizations.Domain.Entitlements;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests.Import;

/// <summary>"Importar de PDF": the file checks, the monthly AI quota and what the reading becomes in the preview.</summary>
public sealed class StatementReadingTests : IAsyncLifetime
{
    private static readonly PlanSnapshotInput AiPlan = FreePlan with
    {
        Limits = new Dictionary<string, long?>(FreePlan.Limits) { [EntitlementCatalog.Limits.AiImportsMonthly] = 2 },
    };

    private readonly AccountsApiFactory _factory = new();
    private readonly StatementExtractorStub _extractor = new();

    public StatementReadingTests() => _factory.TestServices = services =>
    {
        services.RemoveAll<IStatementExtractor>();
        _ = services.AddSingleton<IStatementExtractor>(_extractor);
    };

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, AiPlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed class StatementExtractorStub : IStatementExtractor
    {
        public bool Configured { get; set; } = true;
        public Func<StatementExtractionResult> Answer { get; set; } = () => new(ExtractionStatus.Ok,
            new ProposedStatement
            {
                DocumentType = "bank_statement",
                Rows = [new ProposedStatementRow { Date = "2026-10-02", Name = "CONTINENTE", Amount = 32.73m, Type = "expense" }],
            }, 900, 300, "stub");
        public int Calls { get; private set; }
        public ExtractionContext? LastContext { get; private set; }

        public bool IsConfigured => Configured;

        public Task<StatementExtractionResult> ExtractStatementAsync(DocumentFile file, ExtractionContext context, CancellationToken cancellationToken)
        {
            Calls++;
            LastContext = context;
            return Task.FromResult(Answer());
        }
    }

    private static MultipartFormDataContent File(string contentType = "application/pdf", string name = "extrato.pdf", byte[]? bytes = null)
    {
        var content = new ByteArrayContent(bytes ?? System.Text.Encoding.ASCII.GetBytes($"%PDF-1.4 {Guid.NewGuid()} /Type /Page"));
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { content, "file", name } };
    }

    private async Task<(Guid AccountId, HttpClient Owner)> CreateAsync()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var food = await CreateCategoryAsync(owner, accountId, "Alimentação");
        _ = await CreateSubCategoryAsync(owner, accountId, food.Id, "Supermercado");
        _ = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 6 });
        return (accountId, owner);
    }

    private static Task<HttpResponseMessage> PreviewAsync(Guid accountId, HttpClient owner, MultipartFormDataContent file)
        => owner.PostAsync($"v1/account/{accountId}/financial-movement/import/statement-preview", file, TestContext.Current.CancellationToken);

    private static async Task<int> ErrorCodeAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        return (await ErrorAsync(response)).Code;
    }

    [Fact]
    public async Task AStatement_BecomesAPreviewOfTheRowsReadAndCountsOneImport()
    {
        var (accountId, owner) = await CreateAsync();

        var preview = await ReadAsync<ImportPreviewOutput>(await PreviewAsync(accountId, owner, File()));

        preview.Source.Should().Be(ImportSources.Statement);
        preview.DocumentType.Should().Be("bank_statement");
        preview.FileName.Should().Be("extrato.pdf");
        var row = preview.Rows.Should().ContainSingle().Subject;
        row.Name.Should().Be("CONTINENTE");
        row.Value.Should().Be(32.73m);
        preview.Usage.Should().Be(new AiUsageOutput(1, 2));
        _extractor.LastContext!.SubCategories.Select(s => s.Name).Should().Contain("Supermercado");
        _extractor.LastContext.PaymentMethods.Select(p => p.Name).Should().Contain("Débito");
    }

    [Theory]
    [InlineData("application/zip")]
    [InlineData("text/plain")]
    public async Task AFileOfAnotherType_IsRefusedBeforeCallingTheAi(string contentType)
    {
        var (accountId, owner) = await CreateAsync();

        var code = await ErrorCodeAsync(await PreviewAsync(accountId, owner, File(contentType, "x.bin")));

        code.Should().Be(16_066);
        _extractor.Calls.Should().Be(0);
    }

    [Fact]
    public async Task AnEmptyFile_IsRefused()
    {
        var (accountId, owner) = await CreateAsync();

        var code = await ErrorCodeAsync(await PreviewAsync(accountId, owner, File(bytes: [])));

        code.Should().Be(16_066);
    }

    [Fact]
    public async Task APdfWithMoreThanTwentyPages_IsRefused()
    {
        var (accountId, owner) = await CreateAsync();
        var pages = System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("/Type /Page ", AiDraftService.MaxStatementPages + 1)));

        var code = await ErrorCodeAsync(await PreviewAsync(accountId, owner, File(bytes: pages)));

        code.Should().Be(16_067);
        _extractor.Calls.Should().Be(0);
    }

    [Fact]
    public async Task WithoutAnAiKeyConfigured_TheReadingIsRefused()
    {
        var (accountId, owner) = await CreateAsync();
        _extractor.Configured = false;

        var code = await ErrorCodeAsync(await PreviewAsync(accountId, owner, File()));

        code.Should().Be(16_069);
    }

    [Fact]
    public async Task WhenTheAiIsUnavailable_NothingIsCounted()
    {
        var (accountId, owner) = await CreateAsync();
        _extractor.Answer = () => StatementExtractionResult.Failed(ExtractionStatus.Unavailable, "stub");

        var code = await ErrorCodeAsync(await PreviewAsync(accountId, owner, File()));
        _extractor.Answer = () => StatementExtractionResult.Failed(ExtractionStatus.NotConfigured, "stub");
        var notConfigured = await ErrorCodeAsync(await PreviewAsync(accountId, owner, File()));

        code.Should().Be(16_070);
        notConfigured.Should().Be(16_069);
        _extractor.Answer = () => StatementExtractionResult.Failed(ExtractionStatus.Unavailable, "stub");
        _ = await ErrorCodeAsync(await PreviewAsync(accountId, owner, File()));
        _extractor.Answer = new StatementExtractorStub().Answer;
        var preview = await ReadAsync<ImportPreviewOutput>(await PreviewAsync(accountId, owner, File()));
        preview.Usage.Should().Be(new AiUsageOutput(1, 2));
    }

    [Fact]
    public async Task AReadingWithoutRows_IsUnreadableAndDoesNotCountInTheQuota()
    {
        var (accountId, owner) = await CreateAsync();
        _extractor.Answer = () => new(ExtractionStatus.Ok, new ProposedStatement { DocumentType = "other", Rows = [] }, 10, 10, "stub");

        var empty = await ErrorCodeAsync(await PreviewAsync(accountId, owner, File()));
        _extractor.Answer = () => new(ExtractionStatus.Ok,
            new ProposedStatement { Rows = [new ProposedStatementRow { Date = "2026-10-02", Name = "X", Amount = 1m, Type = "expense" }] }, 1, 1, "stub");
        var preview = await ReadAsync<ImportPreviewOutput>(await PreviewAsync(accountId, owner, File()));

        empty.Should().Be(16_071);
        preview.Usage.Should().Be(new AiUsageOutput(1, 2));
    }

    [Fact]
    public async Task TheMonthlyQuota_BlocksTheReadingOnceItIsUsedUp()
    {
        var (accountId, owner) = await CreateAsync();
        (await PreviewAsync(accountId, owner, File())).EnsureSuccessStatusCode();
        (await PreviewAsync(accountId, owner, File())).EnsureSuccessStatusCode();

        var code = await ErrorCodeAsync(await PreviewAsync(accountId, owner, File()));

        code.Should().Be(16_068);
        _extractor.Calls.Should().Be(2);
    }

}
