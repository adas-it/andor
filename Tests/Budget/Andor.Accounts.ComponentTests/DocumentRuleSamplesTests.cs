using Andor.Accounts.Application.Ai.Documents;
using FluentAssertions;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// The rules over a reading without mistakes of each document of <c>Fixtures/Rules/</c>: no key and no network. When this
/// passes and <see cref="DocumentRuleReadingExternalTests"/> fails, the mistake is in the reading, not in the rule.
/// </summary>
public sealed class DocumentRuleSamplesTests
{
    [Theory]
    [MemberData(nameof(DocumentRuleSamples.FileNames), MemberType = typeof(DocumentRuleSamples))]
    public void ARightReading_FollowsTheRule_WithNothingLeftToAsk(string fileName)
    {
        var sample = DocumentRuleSamples.Get(fileName);
        File.Exists(sample.Path).Should().BeTrue();
        DocumentContents.Problems(sample.Content).Should().BeEmpty();

        var result = MovementProposals.Build(sample.Content, DocumentRuleSamples.Choices, [sample.Rule], sample.Context);

        sample.ShouldFollowTheRule(result.Built, result.Ruled);
        result.Missing.Should().BeEmpty(string.Join(", ", result.LinesWithoutSubCategory));
    }
}
