using Andor.Chat.Application;
using Andor.Chat.Domain;
using Andor.Chat.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Andor.Chat.ComponentTests;

/// <summary>Mentions of names with spaces (#76) and removal of the chat of a deleted account (#73).</summary>
public sealed class ChatDataTests
{
    private static readonly ChatMember Maria = new(Guid.NewGuid(), "Ana Maria Souza", "AS");
    private static readonly ChatMember Ana = new(Guid.NewGuid(), "Ana Lima", "AL");

    [Fact]
    public void AFullNameWins_OtherwiseTheFirstName()
    {
        ChatMentions.Find("oi @ana maria souza, viu?", [Maria, Ana]).Should().Equal(Maria.UserId);
        ChatMentions.Find("@Ana viu?", [Maria, Ana]).Should().BeEquivalentTo([Maria.UserId, Ana.UserId]);
        ChatMentions.Find("@Ana Limao e mail@ana.test", [Maria, Ana]).Should().HaveCount(2);
        ChatMentions.Find("nada aqui", [Maria]).Should().BeEmpty();
    }

    [Fact]
    public async Task ADeletedAccount_LosesItsChat()
    {
        await using var context = new ChatContext(new DbContextOptionsBuilder<ChatContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);
        var gone = Guid.NewGuid();
        var kept = Guid.NewGuid();
        context.Messages.Add(ChatMessage.FromUser(gone, null, Guid.NewGuid(), "bye", null, null, DateTime.UtcNow));
        context.Messages.Add(ChatMessage.FromUser(kept, null, Guid.NewGuid(), "stay", null, null, DateTime.UtcNow));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        await new ChatDataEraser(context).EraseAsync(gone, TestContext.Current.CancellationToken);

        context.Messages.Select(m => m.AccountId).Should().Equal(kept);
    }
}
