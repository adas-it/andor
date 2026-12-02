using Andor.Chat.Application;
using Andor.Chat.Contracts;
using Andor.Chat.Domain;

namespace Andor.Chat.ComponentTests;

/// <summary>Spec chat-conta §2.3 (domain): topic lifecycle, the 15-minute edit window, read-only system messages.</summary>
public sealed class ChatDomainTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly Guid Author = Guid.NewGuid();

    [Fact]
    public void Topic_resolves_once_and_reopens()
    {
        var topic = ChatTopic.Open(Account, Guid.NewGuid(), Author, Now);
        Assert.Equal(ChatTopicStatus.Open, topic.Status);
        Assert.Equal(ChatError.AlreadyOpen, topic.Reopen(Now));

        Assert.Equal(ChatError.None, topic.Resolve(Author, Now.AddMinutes(1)));
        Assert.Equal(Author, topic.ResolvedBy);
        Assert.Equal(ChatError.AlreadyResolved, topic.Resolve(Author, Now));

        Assert.Equal(ChatError.None, topic.Reopen(Now.AddMinutes(2)));
        Assert.Null(topic.ResolvedBy);
    }

    [Fact]
    public void Edit_only_by_author_within_15_minutes()
    {
        var message = ChatMessage.FromUser(Account, null, Author, "oi", null, null, Now);
        Assert.Equal(ChatError.NotAuthor, message.Edit(Guid.NewGuid(), "x", Now));
        Assert.Equal(ChatError.None, message.Edit(Author, "olá", Now.AddMinutes(15)));
        Assert.Equal(ChatError.EditWindowClosed, message.Edit(Author, "tarde", Now.AddMinutes(15).AddSeconds(1)));
        Assert.Equal("olá", message.Text);
    }

    [Fact]
    public void Deleted_message_cannot_be_edited_and_keeps_no_text()
    {
        var message = ChatMessage.FromUser(Account, null, Author, "segredo", null, null, Now);
        Assert.Equal(ChatError.None, message.Delete(Author, Now.AddHours(5)));
        Assert.Equal(string.Empty, message.Text);
        Assert.Equal(ChatError.Deleted, message.Edit(Author, "x", Now));
    }

    [Fact]
    public void System_message_never_changes()
    {
        var message = ChatMessage.FromSystem(Account, null, "Ana alterou", Guid.NewGuid(), "{}", Now);
        Assert.Equal(ChatError.SystemNotEditable, message.Edit(Author, "x", Now));
        Assert.Equal(ChatError.SystemNotEditable, message.Delete(Author, Now));
    }

    [Fact]
    public void Merge_keeps_first_from_takes_last_to_and_drops_fields_back_to_start()
    {
        var first = new ChatSystemPayload("edited", Author, null, "Jantar",
            [new ChatChangeOutput("category", "Alimentação", "Lazer"), new ChatChangeOutput("value", "10", "20")]);
        var later = new ChatSystemPayload("edited", Author, null, "Jantar",
            [new ChatChangeOutput("category", "Lazer", "Restaurantes"), new ChatChangeOutput("value", "20", "10")]);

        var merged = first.Merge(later);

        var change = Assert.Single(merged.Changes);
        Assert.Equal(("category", "Alimentação", "Restaurantes"), (change.Field, change.From, change.To));
    }

    [Fact]
    public void Mentions_match_first_or_full_name()
    {
        var ana = new ChatMember(Guid.NewGuid(), "Ana Souza", "AS");
        var bia = new ChatMember(Guid.NewGuid(), "Bia Lima", "BL");
        Assert.Equal([ana.UserId], ChatMentions.Find("@ana pode ver? email@bia.com", [ana, bia]));
    }

    [Fact]
    public void System_text_describes_one_field()
        => Assert.Equal("Ana alterou a categoria de \"Jantar\": Alimentação → Lazer",
            ChatSystemTexts.Describe(new ChatSystemPayload("edited", Author, null, "Jantar", [new ChatChangeOutput("category", "Alimentação", "Lazer")]),
                "Ana"));
}
