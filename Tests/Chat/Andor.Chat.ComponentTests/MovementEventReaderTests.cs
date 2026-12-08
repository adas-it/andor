using System.Text.Json;
using Andor.Chat.Application;
using Andor.Chat.Contracts;

namespace Andor.Chat.ComponentTests;

/// <summary>What the chat takes from the movement events of Accounts.</summary>
public sealed class MovementEventReaderTests
{
    private static string Body(int? action, bool direct = true, Guid? creator = null) => JsonSerializer.Serialize(new
    {
        Id = Guid.NewGuid(),
        UserId = Guid.NewGuid(),
        FinancialMovementId = Guid.NewGuid(),
        MovementName = "Jantar",
        CreatorUserId = creator ?? Guid.NewGuid(),
        DirectChange = direct,
        MovementHistory = action is null
            ? null
            : new { Action = action, Diffs = new[] { new ChatChangeOutput("value", "1.00", "2.00"), new ChatChangeOutput("status", "1", "2") } },
    });

    [Theory]
    [InlineData(2, "edited", 1)]
    [InlineData(6, "deleted", 0)]
    [InlineData(8, "reverted", 1)]
    public void Reads_the_changes_a_person_made(int action, string expected, int changes)
    {
        var message = MovementEventReader.Read(Body(action));

        message!.Action.Should().Be(expected);
        message.MovementName.Should().Be("Jantar");
        message.Changes.Should().HaveCount(changes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(null)]
    public void Other_changes_say_nothing(int? action) => MovementEventReader.Read(Body(action)).Should().BeNull();

    [Fact]
    public void Side_effects_say_nothing() => MovementEventReader.Read(Body(6, direct: false)).Should().BeNull();

    [Fact]
    public void A_movement_without_a_known_creator_says_nothing()
        => MovementEventReader.Read(Body(2, creator: Guid.Empty)).Should().BeNull();

    [Theory]
    [InlineData("AccountFinancialMovementEditedDomainEvent", true)]
    [InlineData("AccountFinancialMovementRemovedDomainEvent", true)]
    [InlineData("AccountFinancialMovementAddedDomainEvent", false)]
    public void Reads_only_edits_and_removals(string subject, bool reads) => MovementEventReader.Reads(subject).Should().Be(reads);
}
