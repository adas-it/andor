using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Ai.Assistant;
using Andor.Accounts.Application.Ai.Documents;
using Andor.Accounts.Infrastructure.Ai;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// The documents of <c>Fixtures/Rules/</c> read by the real AI and then put through the rule of the account, in the two ways
/// the app has: the import and Larito's chat. Like <see cref="AnthropicExtractorExternalTests"/>, it runs only when
/// <c>ANTHROPIC_API_KEY</c> is set and is skipped in the pipeline:
/// <c>dotnet test --filter FullyQualifiedName~DocumentRuleReadingExternalTests</c>.
/// </summary>
[Trait("Category", "External")]
public sealed class DocumentRuleReadingExternalTests(ITestOutputHelper output)
{
    private static async Task<DocumentFile> FileOf(DocumentRuleSample sample)
        => new(await File.ReadAllBytesAsync(sample.Path, TestContext.Current.CancellationToken), "application/pdf", "document.pdf");

    private void Write(string way, DocumentRuleSample sample, MovementDraftBuilder.Result built, DocumentRules.Result ruled, string? taxId)
    {
        var draft = built.Draft;
        output.WriteLine($"{way} {sample.FileName}: name={draft.Name} taxId={taxId} value={draft.Value} date={draft.Date:yyyy-MM-dd} sub={draft.SubCategory?.Name} " +
                         $"rules={string.Join(",", ruled.Rules.Select(r => r.Kind))} ignored={ruled.IgnoredDeductions} net={draft.NetValue} " +
                         $"plan={draft.InstallmentPlan?.Count ?? 0} warnings={string.Join(",", built.WarningCodes)}");
        foreach (var line in draft.Lines ?? [])
        {
            output.WriteLine($"  line {line.Label}: {line.Value} -> {line.SubCategory?.Name}");
        }

        foreach (var withheld in draft.Withholdings ?? [])
        {
            output.WriteLine($"  withheld {withheld.Label}: {withheld.Value} -> {withheld.SubCategory?.Name}");
        }
    }

    [Theory]
    [MemberData(nameof(DocumentRuleSamples.FileNames), MemberType = typeof(DocumentRuleSamples))]
    public async Task RealApi_TheImport_FollowsTheRule(string fileName)
    {
        var key = AnthropicExtractorExternalTests.ApiKey();
        Assert.SkipWhen(key is null, AnthropicExtractorExternalTests.NoKey);

        var sample = DocumentRuleSamples.Get(fileName);
        var logger = new AnthropicExtractorExternalTests.ListLogger();
        var extractor = new AnthropicDocumentExtractor(Options.Create(new AiOptions { ApiKey = key! }), logger);

        var result = await extractor.ExtractAsync(await FileOf(sample), sample.Context, TestContext.Current.CancellationToken);

        result.Status.Should().Be(ExtractionStatus.Ok, string.Join(" | ", logger.Messages));
        var ruled = DocumentRules.Apply(result.Proposal!, [sample.Rule], [], sample.Context);
        var built = MovementDraftBuilder.Build(ruled, sample.Context);
        Write("import", sample, built, ruled, result.Proposal!.IssuerTaxId);
        sample.ShouldFollowTheRule(built, ruled);
    }

    [Theory]
    [MemberData(nameof(DocumentRuleSamples.FileNames), MemberType = typeof(DocumentRuleSamples))]
    public async Task RealApi_TheChat_FollowsTheRule(string fileName)
    {
        var key = AnthropicExtractorExternalTests.ApiKey();
        Assert.SkipWhen(key is null, AnthropicExtractorExternalTests.NoKey);

        var sample = DocumentRuleSamples.Get(fileName);
        var reader = new AnthropicDocumentReader(Options.Create(new AiOptions { ApiKey = key! }), Options.Create(new AssistantOptions()),
            NullLogger<AnthropicDocumentReader>.Instance);

        var reading = await reader.ReadAsync(await FileOf(sample), TestContext.Current.CancellationToken);

        reading.Status.Should().Be(ExtractionStatus.Ok);
        var problems = DocumentContents.Problems(reading.Content!);
        var result = MovementProposals.Build(DocumentContents.Settle(reading.Content!, problems), DocumentRuleSamples.Choices, [sample.Rule], sample.Context);
        Write($"chat ({reading.Calls.Count} calls, problems={string.Join(",", problems)})", sample, result.Built, result.Ruled, reading.Content!.Issuer.TaxId);
        sample.ShouldFollowTheRule(result.Built, result.Ruled);
    }
}
