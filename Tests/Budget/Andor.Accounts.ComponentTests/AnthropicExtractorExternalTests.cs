using System.Text;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Infrastructure.Ai;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// Manual check against the real API (costs a fraction of a cent). Runs only with <c>ANTHROPIC_API_KEY</c> set:
/// <c>dotnet test --filter Category=External</c>. The PDF is generated here, with no personal data.
/// </summary>
[Trait("Category", "External")]
public sealed class AnthropicExtractorExternalTests
{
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
        var key = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        var extractor = new AnthropicDocumentExtractor(Options.Create(new AiOptions { ApiKey = key }),
            NullLogger<AnthropicDocumentExtractor>.Instance);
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

        result.Status.Should().Be(ExtractionStatus.Ok);
        var draft = MovementDraftBuilder.Build(result.Proposal!, context).Draft;
        draft.Value.Should().Be(95);
        draft.Name.Should().NotBeNullOrWhiteSpace();
        draft.Status.Should().Be("planned");
    }
}
