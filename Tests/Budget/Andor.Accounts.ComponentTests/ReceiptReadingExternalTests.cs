using System.Globalization;
using System.Text;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Infrastructure.Ai;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// The receipt photos read by the real AI. Like <see cref="AnthropicExtractorExternalTests"/>, it runs only when
/// <c>ANTHROPIC_API_KEY</c> is set and is skipped in the pipeline:
/// <c>dotnet test --filter FullyQualifiedName~ReceiptReadingExternalTests</c>.
/// </summary>
[Trait("Category", "External")]
public sealed class ReceiptReadingExternalTests(ITestOutputHelper output)
{
    private static readonly ContextPaymentMethod Credit = new(Guid.NewGuid(), "Visa", 3, "credit", 18, 25, null, ReceiptSamples.CreditLast4);
    private static readonly ContextPaymentMethod Debit = new(Guid.NewGuid(), "Débito da casa", 2, "debit", null, null, null, ReceiptSamples.DebitLast4);
    private static readonly ContextPaymentMethod OtherDebit = new(Guid.NewGuid(), "Débito pessoal", 2, "debit", null, null, null, ReceiptSamples.OtherDebitLast4);

    private static ExtractionContext Context(params ContextPaymentMethod[] methods)
    {
        static ContextSubCategory Sub(string name, string category) => new(Guid.NewGuid(), name, Guid.NewGuid(), category, "expense", null, null);
        return new ExtractionContext("EUR", new DateOnly(2026, 12, 30),
            [
                Sub(ReceiptSamples.Groceries, "Alimentação"), Sub(ReceiptSamples.Restaurant, "Alimentação"), Sub(ReceiptSamples.Fuel, "Transporte"),
                Sub("Casa e construção", "Compras"), Sub("Beleza", "Compras"), Sub("Brinquedos", "Compras"), Sub(ReceiptSamples.PetFood, "Pets"),
            ],
            methods, []);
    }

    private async Task<(ProposedMovement Proposal, MovementDraftBuilder.Result Built)> ReadAsync(ReceiptSample sample, ExtractionContext context)
    {
        var key = AnthropicExtractorExternalTests.ApiKey();
        Assert.SkipWhen(key is null, AnthropicExtractorExternalTests.NoKey);

        var logger = new AnthropicExtractorExternalTests.ListLogger();
        var extractor = new AnthropicDocumentExtractor(Options.Create(new AiOptions { ApiKey = key! }), logger);
        var file = new DocumentFile(await File.ReadAllBytesAsync(sample.Path, TestContext.Current.CancellationToken), "image/jpeg", "receipt.jpg");
        var result = await extractor.ExtractAsync(file, context, TestContext.Current.CancellationToken);

        result.Status.Should().Be(ExtractionStatus.Ok, string.Join(" | ", logger.Messages));
        var built = MovementDraftBuilder.Build(result.Proposal!, context);
        var draft = built.Draft;
        output.WriteLine($"{sample.FileName}: name={draft.Name} value={draft.Value} date={draft.Date:yyyy-MM-dd} currency={result.Proposal!.Currency} " +
                         $"method={draft.PaymentMethod?.Name} discount={draft.Discount?.Value} {draft.Discount?.Kind} sub={draft.SubCategory?.Name} " +
                         $"taxId={result.Proposal.IssuerTaxId} warnings={string.Join(",", built.WarningCodes)} tokens={result.InputTokens}/{result.OutputTokens}");
        return (result.Proposal, built);
    }

    /// <summary>Without accents, spaces, case and punctuation.</summary>
    private static string Plain(string? text)
        => string.Concat((text ?? "").Normalize(NormalizationForm.FormD)
            .Where(c => char.IsLetterOrDigit(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToUpperInvariant();

    [Theory]
    [MemberData(nameof(ReceiptSamples.FileNames), MemberType = typeof(ReceiptSamples))]
    public async Task RealApi_ReadsTheReceipt(string fileName)
    {
        var sample = ReceiptSamples.Get(fileName);

        var (proposal, built) = await ReadAsync(sample, Context(Credit, Debit, OtherDebit));

        var draft = built.Draft;
        using var _ = new AssertionScope(fileName);
        sample.Names.Should().Contain(n => Plain(draft.Name).Contains(Plain(n)), $"the name read was \"{draft.Name}\"");
        draft.Kind.Should().Be("expense");
        draft.Value.Should().Be(sample.Amount);
        (draft.Date is { } date ? DateOnly.FromDateTime(date) : (DateOnly?)null).Should().Be(sample.Date);
        built.WarningCodes.Should().NotContain(MovementDraftBuilder.Warnings.CurrencyMismatch);
        draft.Discount.Should().Be(sample.StoreBalance is { } balance ? new DraftDiscountOutput(balance, "store_balance") : null);
        if (sample.Last4 is not null)
        {
            draft.PaymentMethod?.Name.Should().Be(new[] { Credit, Debit, OtherDebit }.Single(m => m.Last4 == sample.Last4).Name);
            draft.PaymentMethod.Should().NotBeNull();
        }

        if (sample.OnlySaysVisa)
        {
            draft.PaymentMethod?.Name.Should().Be(Credit.Name);
            draft.PaymentMethod.Should().NotBeNull();
        }

        if (sample.TaxId is not null)
        {
            string.Concat((proposal.IssuerTaxId ?? "").Where(char.IsAsciiDigit)).Should().Be(sample.TaxId);
        }

        if (sample.SubCategory is not null)
        {
            draft.SubCategory?.Name.Should().Be(sample.SubCategory);
            draft.SubCategory.Should().NotBeNull();
        }
    }

    [Fact]
    public async Task RealApi_DoesNotGuessTheMethod_WhenNoCardOfTheAccountHasThoseDigits()
    {
        var sample = ReceiptSamples.Get("2026-12-22-aldi.jpg");

        var (_, built) = await ReadAsync(sample, Context(Credit, Debit));

        built.Draft.Value.Should().Be(sample.Amount);
        built.Draft.PaymentMethod.Should().BeNull();
    }

    /// <summary>
    /// Beauty sets and toy figures in a supermarket are pointed at; plain groceries are not. The purchase keeps the category
    /// of what it mostly is.
    /// </summary>
    [Theory]
    [InlineData("2026-12-23-mercadona.jpg", "cosmetics", "Beleza")]
    [InlineData("2026-12-22-aldi.jpg", "toys", "Brinquedos")]
    [InlineData("2026-12-20-mercadona.jpg", null, ReceiptSamples.Groceries)]
    public async Task RealApi_PointsAtTheItemsOutOfPlace(string fileName, string? group, string category)
    {
        var (proposal, built) = await ReadAsync(ReceiptSamples.Get(fileName), Context(Credit, Debit, OtherDebit));

        var groups = proposal.OddItems!.Select(i => i.Group).Distinct();
        output.WriteLine(string.Join(", ", proposal.OddItems!.Select(i => $"{i.Label} {i.Group} {i.Amount}")));
        groups.Should().Equal(group is null ? [] : [group]);
        built.Draft.SubCategory?.Name.Should().Be(category);
        built.Draft.SubCategory.Should().NotBeNull();
    }
}
