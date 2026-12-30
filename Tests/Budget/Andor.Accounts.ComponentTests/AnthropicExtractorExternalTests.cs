using System.Text;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Infrastructure.Ai;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// The reading of documents by the AI. The one generated here uses the recorded answer (<see cref="AiAnswers"/>); the ones of
/// <c>Fixtures/Private/</c> call the real AI, only when <see cref="AiAnswers.Switch"/> is on and there is a key.
/// </summary>
[Trait("Category", "External")]
public sealed class AnthropicExtractorExternalTests(Xunit.ITestOutputHelper output)
{
    internal const string NoKey = "Needs ANTHROPIC_API_KEY (environment variable or user secrets); never set in the pipeline.";

    /// <summary>For the documents of <c>Fixtures/Private/</c>: their answers are never recorded, so they need the real AI.</summary>
    private static string PrivateKey()
    {
        Assert.SkipUnless(AiAnswers.Real, $"A private document is only read by the real AI: {AiAnswers.Switch}=1.");
        return AiAnswers.RealKey()!;
    }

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

    private static async Task<DocumentFile> FileOf(string folder, string fileName, [System.Runtime.CompilerServices.CallerFilePath] string here = "")
        => new(await File.ReadAllBytesAsync(Path.Combine(Path.GetDirectoryName(here)!, "Fixtures", folder, fileName), TestContext.Current.CancellationToken),
            "application/pdf", fileName);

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
    public Task RealApi_ReadsASimpleInvoice()
        => AiAnswers.RunAsync("simple-invoice", async ai =>
        {
            var logger = new ListLogger();
            var extractor = ai.Extractor(logger);
            var tv = StableId.Of("TV a Cabo");
            var internet = StableId.Of("Internet");
            var debit = StableId.Of("Débito automático");
            var context = new ExtractionContext("EUR", new DateOnly(2026, 9, 2),
                [
                    new ContextSubCategory(tv, "TV a Cabo", StableId.Of("Comunicação"), "Comunicação", "expense", null, null),
                    new ContextSubCategory(internet, "Internet", StableId.Of("Comunicação"), "Comunicação", "expense", null, null),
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
        });

    /// <summary>A real supermarket receipt paid partly with the store's loyalty balance.</summary>
    [Fact]
    public async Task RealApi_ReadsTheStoreBalanceOfAReceiptAsADiscount()
    {
        var key = PrivateKey();
        var path = PrivateFixture("Fatura_Cartao_Continente_20261207_2008.pdf");
        Assert.SkipUnless(File.Exists(path), $"Needs the private fixture {Path.GetFileName(path)} in Fixtures/Private/ (git-ignored).");

        var logger = new ListLogger();
        var extractor = new AnthropicDocumentExtractor(Options.Create(new AiOptions { ApiKey = key }), logger);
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

    /// <summary>A payslip (income) in an account without rules: gross, deductions and net.</summary>
    [Fact]
    public Task RealApi_ReadsAPayslip()
        => AiAnswers.RunAsync("payslip-without-rules", async ai =>
        {
            var logger = new ListLogger();
            var extractor = ai.Extractor(logger);
            var context = new ExtractionContext("EUR", new DateOnly(2026, 7, 25),
                [
                    new ContextSubCategory(StableId.Of("Salário"), "Salário", StableId.Of("Renda"), "Renda", "income", null, null),
                    new ContextSubCategory(StableId.Of("Bónus"), "Bónus", StableId.Of("Renda"), "Renda", "income", null, null),
                    new ContextSubCategory(StableId.Of("Supermercado"), "Supermercado", StableId.Of("Alimentação"), "Alimentação", "expense", null, null),
                    new ContextSubCategory(StableId.Of("IRS"), "IRS", StableId.Of("Impostos"), "Impostos", "expense", null, null),
                    new ContextSubCategory(StableId.Of("Segurança Social"), "Segurança Social", StableId.Of("Impostos"), "Impostos", "expense", null, null),
                    new ContextSubCategory(StableId.Of("Seguro saúde"), "Seguro saúde", StableId.Of("Saúde"), "Saúde", "expense", null, null),
                ],
                [
                    new ContextPaymentMethod(StableId.Of("Transferência"), "Transferência", 5, "transfer", null, null, null),
                    new ContextPaymentMethod(StableId.Of("Retido na fonte"), "Retido na fonte", 8, "withheld_at_source", null, null, null),
                ],
                []);

            var result = await extractor.ExtractAsync(await FileOf("Rules", "holerite-simples.pdf"),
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
            draft.Value.Should().Be(1620);
            DateOnly.FromDateTime(draft.Date!.Value).Should().Be(new DateOnly(2026, 7, 24));
            draft.DocumentType.Should().Be("payslip");
            draft.Withholdings.Should().NotBeNullOrEmpty("a payslip has deductions (tax, social security…)");
            draft.NetValue.Should().Be(1160);
            (draft.Value - draft.Withholdings!.Sum(w => w.Value)).Should().Be(draft.NetValue, "gross − deductions = net");
            built.WarningCodes.Should().NotContain(MovementDraftBuilder.Warnings.PayslipTotalsMismatch);
        });

    private static readonly Guid DebitCardId = StableId.Of("Cartão de débito"), DirectDebitId = StableId.Of("Débito automático"),
        TransferId = StableId.Of("Transferência");
    private static readonly Guid CreditCardId = StableId.Of("Classic Exemplo");

    /// <summary>A family account like the real one: the subcategories a Portuguese statement needs, and a card closing on day 9.</summary>
    private static ExtractionContext StatementContext()
    {
        ContextSubCategory Sub(string name, string category, string type = "expense")
            => new(StableId.Of(name), name, StableId.Of(category), category, type, null, null);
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
                new ContextPaymentMethod(CreditCardId, "Classic Exemplo", 3, "credit", 9, 29, null),
            ],
            []);
    }

    private async Task<ProposedStatement> ReadStatementAsync(AiAnswers ai, string folder, string fileName)
    {
        var logger = new ListLogger();
        var extractor = ai.Extractor(logger);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var context = StatementContext();
        var result = await extractor.ExtractStatementAsync(await FileOf(folder, fileName),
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

    [Fact]
    public Task RealApi_ReadsABankStatement()
        => AiAnswers.RunAsync("bank-statement", async ai =>
        {
            var statement = await ReadStatementAsync(ai, "Statements", "extrato-conta-2026-10.pdf");

            statement.DocumentType.Should().Be("bank_statement");
            var rows = statement.Rows!;
            rows.Count.Should().Be(71, "the statement lists 71 movements, and the balance lines are not movements");
            rows.Where(r => r.Type == "income").Sum(r => r.Amount).Should().Be(2882.55m);
            rows.Where(r => r.Type == "expense").Sum(r => r.Amount).Should().Be(2105.78m, "opening + income - expense = closing balance");
            rows.Should().OnlyContain(r => r.Date!.StartsWith("2026-10") || r.Date!.StartsWith("2026-09"));
            rows.Should().Contain(r => r.Type == "income" && r.Amount == 1850.40m);
        });

    /// <summary>With the cards of two people; the payment of the previous bill and the instalment plan are not purchases.</summary>
    [Fact]
    public Task RealApi_ReadsACardStatement()
        => AiAnswers.RunAsync("card-statement", async ai =>
        {
            var statement = await ReadStatementAsync(ai, "Statements", "extrato-cartao-2026-11.pdf");

            statement.DocumentType.Should().Be("card_statement");
            statement.PaymentMethodId.Should().Be(CreditCardId.ToString());
            var rows = statement.Rows!;
            rows.Should().NotContain(r => r.Amount == 612.35m, "the payment of the previous bill is not a purchase");
            rows.Count.Should().Be(20);
            rows.Where(r => r.Type == "expense").Sum(r => r.Amount).Should().Be(941.39m, "TOTAL DE MOVIMENTOS");
            rows.Where(r => r.Type == "income").Sum(r => r.Amount).Should().Be(25.90m, "a return in a shop");
            rows.Should().OnlyContain(r => r.Date!.StartsWith("2026-10") || r.Date!.StartsWith("2026-11"));
        });

    /// <summary>A single bill uploaded in the list of a statement: one row.</summary>
    [Fact]
    public Task RealApi_ReadsASingleBillAsOneRow()
        => AiAnswers.RunAsync("bill-as-statement", async ai =>
        {
            var statement = await ReadStatementAsync(ai, "Rules", "meo-2026-11.pdf");

            statement.Rows.Should().ContainSingle().Which.Amount.Should().Be(75.65m);
        });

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
