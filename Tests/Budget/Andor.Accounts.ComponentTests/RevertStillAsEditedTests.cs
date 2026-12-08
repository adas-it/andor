using Andor.Accounts.Application.Actors;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;

namespace Andor.Accounts.ComponentTests;

/// <summary>A revert is refused when the movement changed after the edit, even if the history has not caught up.</summary>
public sealed class RevertStillAsEditedTests
{
    private static readonly Guid Category = Guid.NewGuid();

    private static MovementState State(decimal value, string name = "NET", string category = "Home", int status = 1)
        => new(new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc), name, null, value, status, null, null, Category, category, [],
            Guid.Empty, "Debit", null, null, null);

    private static FinancialMovementEvent Edit(MovementState before, MovementState after)
        => FinancialMovementEvent.From(Guid.NewGuid(), Guid.NewGuid(),
            new MovementHistoryEntry { Action = MovementEventAction.Edited, Diffs = MovementState.Diff(before, after), Before = before });

    [Fact]
    public void AsTheEditLeftIt()
        => Assert.True(AccountActor.StillAsEdited(Edit(State(30), State(45)), State(30), State(45)));

    [Fact]
    public void StatusChangesAndRenamesDoNotCount()
        => Assert.True(AccountActor.StillAsEdited(Edit(State(30), State(45)), State(30), State(45, category: "House", status: 2)));

    [Theory]
    [InlineData(60, "NET")]
    [InlineData(45, "FIBER")]
    [InlineData(30, "NET")]
    public void ChangedSinceThen(int value, string name)
        => Assert.False(AccountActor.StillAsEdited(Edit(State(30), State(45)), State(30), State(value, name)));
}
