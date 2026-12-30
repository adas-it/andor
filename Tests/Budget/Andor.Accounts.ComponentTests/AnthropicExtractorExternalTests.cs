using System.Text;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Infrastructure.Ai;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// Manual check against the real API (costs a fraction of a cent). Runs only when <c>ANTHROPIC_API_KEY</c> is set, as an
/// environment variable or in the user secrets of this project: <c>dotnet test --filter Category=External</c>. The PDF is generated here, with no personal data.
/// </summary>
[Trait("Category", "External")]
public sealed class AnthropicExtractorExternalTests(Xunit.ITestOutputHelper output)
{
    internal const string NoKey = "Needs ANTHROPIC_API_KEY (environment variable or user secrets); never set in the pipeline.";

    /// <summary>The key from the environment or the user secrets; null (never an exception) when there is none.</summary>
    internal static string? ApiKey()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return fromEnvironment;
        }

        try
        {
            var fromSecrets = new ConfigurationBuilder().AddUserSecrets<AnthropicExtractorExternalTests>(optional: true).Build()["ANTHROPIC_API_KEY"];
            return string.IsNullOrWhiteSpace(fromSecrets) ? null : fromSecrets;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary><c>Fixtures/Private/</c> is git-ignored: real documents with personal data stay on this machine.</summary>
    private static string PrivateFixture(string fileName, [System.Runtime.CompilerServices.CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(here)!, "Fixtures", "Private", fileName);

    private static byte[] SampleInvoicePdf()
    {
        const string text = "BT /F1 12 Tf 50 750 Td (MEO - Fatura FT 2026/091842) Tj 0 -20 Td (Data de emissao: 2026-09-01) Tj " +
                            "0 -20 Td (Data limite de pagamento: 2026-09-08) Tj 0 -20 Td (TV 25,00 EUR  Internet 70,00 EUR) Tj " +
                            "0 -20 Td (Total a pagar: 95,00 EUR) Tj 0 -20 Td (Pagamento por debito direto) Tj ET";
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {text.Length} >>\nstream\n{text}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            pdf.Append($"{offset:D10} 00000 n \n");
        }

        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    [Fact]
    public async Task RealApi_ReadsASimpleInvoice()
    {
        // skipped (not failed) when there is no key: the pipeline never calls the real API
        var key = ApiKey();
        Assert.SkipWhen(key is null, NoKey);

        var logger = new ListLogger();
        var extractor = new AnthropicDocumentExtractor(Options.Create(new AiOptions { ApiKey = key! }), logger);
        var tv = Guid.NewGuid();
        var internet = Guid.NewGuid();
        var debit = Guid.NewGuid();
        var context = new ExtractionContext("EUR", new DateOnly(2026, 9, 2),
            [
                new ContextSubCategory(tv, "TV a Cabo", Guid.NewGuid(), "Comunicação", "expense", null, null),
                new ContextSubCategory(internet, "Internet", Guid.NewGuid(), "Comunicação", "expense", null, null),
            ],
            [new ContextPaymentMethod(debit, "Débito automático", 6, "automatic_debit", null, null, null)],
            []);

        var result = await extractor.ExtractAsync(new DocumentFile(SampleInvoicePdf(), "application/pdf", "meo.pdf"), context,
            CancellationToken.None);

        result.Status.Should().Be(ExtractionStatus.Ok, string.Join(" | ", logger.Messages));
        var draft = MovementDraftBuilder.Build(result.Proposal!, context).Draft;
        draft.Value.Should().Be(95);
        draft.Name.Should().NotBeNullOrWhiteSpace();
        draft.Status.Should().Be("planned");
    }

    /// <summary>A real supermarket receipt paid partly with the store's loyalty balance.</summary>
    [Fact]
    public async Task RealApi_ReadsTheStoreBalanceOfAReceiptAsADiscount()
    {
        var key = ApiKey();
        var path = PrivateFixture("Fatura_Cartao_Continente_20261207_2008.pdf");
        Assert.SkipWhen(key is null, NoKey);
        Assert.SkipUnless(File.Exists(path), $"Needs the private fixture {Path.GetFileName(path)} in Fixtures/Private/ (git-ignored).");

        var logger = new ListLogger();
        var extractor = new AnthropicDocumentExtractor(Options.Create(new AiOptions { ApiKey = key! }), logger);
        var market = Guid.NewGuid();
        var visa = Guid.NewGuid();
        var context = new ExtractionContext("EUR", new DateOnly(2026, 12, 8),
            [new ContextSubCategory(market, "Supermercado", Guid.NewGuid(), "Alimentação", "expense", null, null)],
            [new ContextPaymentMethod(visa, "VISA", 3, "credit", 18, 25, null)],
            []);

        var result = await extractor.ExtractAsync(
            new DocumentFile(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken), "application/pdf", "receipt.pdf"),
            context, CancellationToken.None);

        result.Status.Should().Be(ExtractionStatus.Ok, string.Join(" | ", logger.Messages));
        var built = MovementDraftBuilder.Build(result.Proposal!, context);
        var draft = built.Draft;
        draft.Value.Should().Be(23.09m);
        // all that left the loyalty card: 0,88 taken before the total and 18,17 used to pay
        draft.Discount.Should().Be(new Andor.Accounts.Contracts.FinancialMovements.Response.DraftDiscountOutput(19.05m, "store_balance"));
        draft.GrossValue.Should().Be(42.14m);
        DateOnly.FromDateTime(draft.Date!.Value).Should().Be(new DateOnly(2026, 12, 7));
        draft.SubCategory!.Name.Should().Be("Supermercado");
        built.WarningCodes.Should().NotContain(MovementDraftBuilder.Warnings.LowConfidencePaymentMethod);
        draft.PaymentMethod.Should().NotBeNull();
        draft.PaymentMethod!.Name.Should().Be("VISA");
    }

    /// <summary>
    /// A real payslip (income) read by the AI. Skipped when the key or the file is missing; the file lives only in the
    /// git-ignored <c>Fixtures/Private/</c>. The draft goes to the test output, never to an assertion message in CI.
    /// </summary>
    [Fact]
    public async Task RealApi_ReadsAPayslip()
    {
        // skipped (not failed) without the key or the file: Fixtures/Private/ is git-ignored, so it never exists in the pipeline
        var key = ApiKey();
        var path = PrivateFixture("Payslip_2026-10-22.pdf");
        Assert.SkipWhen(key is null, NoKey);
        Assert.SkipUnless(File.Exists(path), $"Needs the private fixture {Path.GetFileName(path)} in Fixtures/Private/ (git-ignored).");

        var logger = new ListLogger();
        var extractor = new AnthropicDocumentExtractor(Options.Create(new AiOptions { ApiKey = key! }), logger);
        var salary = Guid.NewGuid();
        var bonus = Guid.NewGuid();
        var transfer = Guid.NewGuid();
        var context = new ExtractionContext("EUR", new DateOnly(2026, 10, 25),
            [
                new ContextSubCategory(salary, "Salário", Guid.NewGuid(), "Renda", "income", null, null),
                new ContextSubCategory(bonus, "Bónus", Guid.NewGuid(), "Renda", "income", null, null),
                new ContextSubCategory(Guid.NewGuid(), "Supermercado", Guid.NewGuid(), "Alimentação", "expense", null, null),
                new ContextSubCategory(Guid.NewGuid(), "IRS", Guid.NewGuid(), "Impostos", "expense", null, null),
                new ContextSubCategory(Guid.NewGuid(), "Segurança Social", Guid.NewGuid(), "Impostos", "expense", null, null),
                new ContextSubCategory(Guid.NewGuid(), "Seguro saúde", Guid.NewGuid(), "Saúde", "expense", null, null),
            ],
            [
                new ContextPaymentMethod(transfer, "Transferência", 5, "transfer", null, null, null),
                new ContextPaymentMethod(Guid.NewGuid(), "Retido na fonte", 8, "withheld_at_source", null, null, null),
            ],
            []);

        var result = await extractor.ExtractAsync(new DocumentFile(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken), "application/pdf", Path.GetFileName(path)),
            context, CancellationToken.None);

        result.Status.Should().Be(ExtractionStatus.Ok, string.Join(" | ", logger.Messages));
        var built = MovementDraftBuilder.Build(result.Proposal!, context);
        var draft = built.Draft;
        output.WriteLine($"tokens: {result.InputTokens} in / {result.OutputTokens} out");
        output.WriteLine($"documentType={draft.DocumentType} kind={draft.Kind} name={draft.Name} value={draft.Value} {draft.Currency} " +
                         $"date={draft.Date:yyyy-MM-dd} status={draft.Status} subCategory={draft.SubCategory?.Name} " +
                         $"payment={draft.PaymentMethod?.Name} repeat={draft.RepeatMonthly}");
        output.WriteLine($"aiFields: {string.Join(", ", draft.AiFields)} · warnings: {string.Join(", ", built.WarningCodes)}");
        foreach (var line in draft.Lines ?? [])
        {
            output.WriteLine($"  + {line.Label}: {line.Value} ({line.SubCategory?.Name ?? "sem subcategoria"})");
        }

        foreach (var withholding in draft.Withholdings ?? [])
        {
            output.WriteLine($"  - {withholding.Label}: {withholding.Value} ({withholding.SubCategory?.Name ?? "sem subcategoria"})");
        }

        output.WriteLine($"net: {draft.NetValue}");

        built.IsUnreadable.Should().BeFalse();
        draft.Kind.Should().Be("income");
        draft.Value.Should().BeGreaterThan(0);
        draft.Date.Should().NotBeNull();
        draft.DocumentType.Should().Be("payslip");
        draft.Withholdings.Should().NotBeNullOrEmpty("a payslip has deductions (tax, social security…)");
        draft.NetValue.Should().BeGreaterThan(0);
        (draft.Value - draft.Withholdings!.Sum(w => w.Value)).Should().Be(draft.NetValue, "gross − deductions = net");
        built.WarningCodes.Should().NotContain(MovementDraftBuilder.Warnings.PayslipTotalsMismatch);
    }

    private static readonly Guid DebitCardId = Guid.NewGuid(), DirectDebitId = Guid.NewGuid(), TransferId = Guid.NewGuid();
    private static readonly Guid CreditCardId = Guid.NewGuid();

    /// <summary>A family account like the real one: the subcategories a Portuguese statement needs, and a card closing on day 9.</summary>
    private static ExtractionContext StatementContext()
    {
        ContextSubCategory Sub(string name, string category, string type = "expense")
            => new(Guid.NewGuid(), name, Guid.NewGuid(), category, type, null, null);
        return new ExtractionContext("EUR", new DateOnly(2026, 11, 29),
            [
                Sub("Supermercado", "Alimentação"), Sub("Restaurante", "Alimentação"), Sub("Farmácia", "Saúde"), Sub("Veterinário", "Pets"),
                Sub("Pedágio", "Transporte"), Sub("Combustível", "Transporte"), Sub("Estacionamento", "Transporte"),
                Sub("Internet", "Comunicação"), Sub("Água", "Moradia"), Sub("Energia", "Moradia"), Sub("Financiamento", "Moradia"),
                Sub("Seguro de vida", "Seguros"), Sub("Roupas", "Vestuário"), Sub("Assinaturas", "Lazer"), Sub("Tarifas bancárias", "Serviços Financeiros"),
                Sub("Juros", "Serviços Financeiros"), Sub("Compras online", "Compras"), Sub("Casa e construção", "Compras"),
                Sub("Salário", "Renda", "income"), Sub("Transferência recebida", "Renda", "income"), Sub("Reembolso", "Renda", "income"),
            ],
            [
                new ContextPaymentMethod(DebitCardId, "Cartão de débito", 2, "debit", null, null, null),
                new ContextPaymentMethod(DirectDebitId, "Débito automático", 6, "automatic_debit", null, null, null),
                new ContextPaymentMethod(TransferId, "Transferência", 5, "transfer", null, null, null),
                new ContextPaymentMethod(CreditCardId, "Classic CEMG", 3, "credit", 9, 29, null),
            ],
            []);
    }

    private async Task<ProposedStatement> ReadStatementAsync(string fileName)
    {
        var key = ApiKey();
        var path = PrivateFixture(fileName);
        Assert.SkipWhen(key is null, NoKey);
        Assert.SkipUnless(File.Exists(path), $"Needs the private fixture {fileName} in Fixtures/Private/ (git-ignored).");

        var logger = new ListLogger();
        var extractor = new AnthropicDocumentExtractor(Options.Create(new AiOptions { ApiKey = key! }), logger);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var context = StatementContext();
        var result = await extractor.ExtractStatementAsync(new DocumentFile(await File.ReadAllBytesAsync(path), "application/pdf", fileName),
            context, CancellationToken.None);

        result.Status.Should().Be(ExtractionStatus.Ok, string.Join(" | ", logger.Messages));
        var statement = result.Statement!;
        output.WriteLine($"{fileName}: {statement.DocumentType}, {statement.Rows?.Count} rows, {watch.ElapsedMilliseconds} ms, " +
                         $"tokens {result.InputTokens} in / {result.OutputTokens} out, card={statement.PaymentMethodId}");
        foreach (var row in statement.Rows ?? [])
        {
            output.WriteLine($"  {row.Date} {row.Type,-7} {row.Amount,10:0.00} {row.Name} · {row.Description} · " +
                             $"sub={context.SubCategories.FirstOrDefault(s => s.Id.ToString() == row.SubCategoryId)?.Name} " +
                             $"pay={(row.PaymentMethodId == DebitCardId.ToString() ? "debit" : row.PaymentMethodId == DirectDebitId.ToString() ? "dd" : row.PaymentMethodId == TransferId.ToString() ? "transfer" : row.PaymentMethodId == CreditCardId.ToString() ? "card" : row.PaymentMethodId)}");
        }

        return statement;
    }

    /// <summary>Montepio account statement, October 2026: 85 movements, balance 407,49 → 228,22.</summary>
    [Fact]
    public async Task RealApi_ReadsABankStatement()
    {
        var statement = await ReadStatementAsync("BankStatement_2026-10.pdf");

        statement.DocumentType.Should().Be("bank_statement");
        var rows = statement.Rows!;
        rows.Count.Should().Be(85, "the statement lists 85 movements and no balance lines");
        var net = rows.Sum(r => r.Type == "income" ? r.Amount : -r.Amount);
        net.Should().BeApproximately(228.22m - 407.49m, 5m, "opening + movements = closing balance");
        rows.Should().OnlyContain(r => r.Date!.StartsWith("2026-10"));
        rows.Should().Contain(r => r.Type == "income" && r.Amount == 2611.14m);
    }

    /// <summary>Montepio card statement 11/2026: 36 lines in "Detalhe de Movimentos" (4.169,20); payments and installment plans are out.</summary>
    [Fact]
    public async Task RealApi_ReadsACardStatement()
    {
        var statement = await ReadStatementAsync("CardStatement_2026-11.pdf");

        statement.DocumentType.Should().Be("card_statement");
        statement.PaymentMethodId.Should().Be(CreditCardId.ToString());
        var rows = statement.Rows!;
        rows.Should().NotContain(r => r.Amount == 3100.32m || r.Amount == 1035.53m, "payments of previous bills are not purchases");
        rows.Where(r => r.Type == "expense").Sum(r => r.Amount).Should().BeApproximately(4169.20m, 25m, "TOTAL DE MOVIMENTOS");
        rows.Should().OnlyContain(r => r.Date!.StartsWith("2026-10") || r.Date!.StartsWith("2026-11"));
    }

    /// <summary>A single MEO bill uploaded in the list: one row of 75,65.</summary>
    [Fact]
    public async Task RealApi_ReadsASingleBillAsOneRow()
    {
        var statement = await ReadStatementAsync("Bill_MEO_2026-11.pdf");

        statement.Rows.Should().ContainSingle().Which.Amount.Should().Be(75.65m);
    }

    internal sealed class ListLogger : Microsoft.Extensions.Logging.ILogger<AnthropicDocumentExtractor>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }
}
