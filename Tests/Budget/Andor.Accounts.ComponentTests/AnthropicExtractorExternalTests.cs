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
    private const string NoKey = "Needs ANTHROPIC_API_KEY (environment variable or user secrets); never set in the pipeline.";

    /// <summary>The key from the environment or the user secrets; null (never an exception) when there is none.</summary>
    private static string? ApiKey()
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

        var result = await extractor.ExtractAsync(new DocumentFile(await File.ReadAllBytesAsync(path), "application/pdf", Path.GetFileName(path)),
            context, CancellationToken.None);

        result.Status.Should().Be(ExtractionStatus.Ok, string.Join(" | ", logger.Messages));
        var built = MovementDraftBuilder.Build(result.Proposal!, context);
        var draft = built.Draft;
        output.WriteLine($"tokens: {result.InputTokens} in / {result.OutputTokens} out");
        output.WriteLine($"documentType={draft.DocumentType} kind={draft.Kind} name={draft.Name} value={draft.Value} {draft.Currency} " +
                         $"date={draft.Date:yyyy-MM-dd} status={draft.Status} subCategory={draft.SubCategory?.Name} " +
                         $"payment={draft.PaymentMethod?.Name} repeat={draft.RepeatMonthly}");
        output.WriteLine($"aiFields: {string.Join(", ", draft.AiFields)} · warnings: {string.Join(", ", built.Warnings)}");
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
        built.Warnings.Should().NotContain(MovementDraftBuilder.Warnings.PayslipTotalsMismatch);
    }

    private sealed class ListLogger : Microsoft.Extensions.Logging.ILogger<AnthropicDocumentExtractor>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }
}
