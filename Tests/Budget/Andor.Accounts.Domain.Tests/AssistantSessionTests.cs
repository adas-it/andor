using Andor.Accounts.Domain.Ai;
using FluentAssertions;

namespace Andor.Accounts.Domain.Tests;

public sealed class AssistantSessionTests
{
    [Fact]
    public void TheTitle_IsTheFirstQuestionWithOneSpaceBetweenWords()
        => AssistantSession.TitleOf("  Quanto   gastamos\n este mês? ").Should().Be("Quanto gastamos este mês?");

    [Fact]
    public void ALongTitle_IsCutWithAnEllipsis_NotInTheMiddleOfAnEmoji()
    {
        AssistantSession.TitleOf(new string('a', 200)).Should().HaveLength(AssistantSession.MaxTitleLength).And.EndWith("…");
        // the emoji would be split at the cut: it is left out whole
        var title = AssistantSession.TitleOf(new string('a', AssistantSession.MaxTitleLength - 2) + "😀 fim");
        title.Should().Be(new string('a', AssistantSession.MaxTitleLength - 2) + "…");
    }

    [Fact]
    public void ASession_ExpiresThirtyDaysAfterItsLastMessage()
    {
        var now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
        var session = AssistantSession.New(Guid.NewGuid(), Guid.NewGuid(), "Oi", "[]", now);

        session.IsExpired(now.AddDays(29)).Should().BeFalse();
        session.IsExpired(now.AddDays(30)).Should().BeTrue();
        var before = session.Version;
        session.Update("[]", now.AddDays(29));
        session.IsExpired(now.AddDays(30)).Should().BeFalse();
        session.Version.Should().NotBe(before);
    }
}
