using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

/// <summary>A change of a movement raises one event, which carries what every consumer needs.</summary>
public sealed class MovementSingleEventTests
{
    private static async Task<(MovementFixture Fixture, FinancialMovement Movement)> AddedAsync()
    {
        var f = await MovementFixture.CreateAsync();
        var movement = f.Created(f.Simple());
        Assert.True(f.Account.AddFinancialMovement(movement, f.OwnerId).IsSuccess);
        f.Account.ClearEvents();
        return (f, movement);
    }

    private static MovementHistoryEntry Entry(MovementEventAction action)
        => new() { Action = action, OccurredAt = MovementFixture.Now, Origin = MovementEventOrigin.Web };

    [Fact]
    public async Task Delete_RaisesOnlyTheRemovedEvent_WithTheHistory()
    {
        var (f, movement) = await AddedAsync();

        Assert.True(f.Account.RemoveFinancialMovement(movement, f.OwnerId).IsSuccess);
        f.Account.RecordMovementHistory(movement, Entry(MovementEventAction.Deleted), direct: true);

        var removed = Assert.IsType<AccountFinancialMovementRemovedDomainEvent>(Assert.Single(f.Account.Events));
        Assert.Equal(movement.Id.Value, removed.FinancialMovementId);
        Assert.Equal(movement.Name, removed.MovementName);
        Assert.Equal(movement.CreatedByUserId, removed.CreatorUserId);
        Assert.True(removed.DirectChange);
        Assert.Equal(MovementEventAction.Deleted, removed.MovementHistory!.Action);
    }

    [Fact]
    public async Task Revert_KeepsWhoseEditWasUndone_InTheEditedEvent()
    {
        var (f, movement) = await AddedAsync();
        var editor = Guid.NewGuid();

        Assert.True(f.Account.ReviseFinancialMovement(movement, f.Simple(10), f.OwnerId, MovementFixture.Now).IsSuccess);
        f.Account.RecordMovementHistory(movement, Entry(MovementEventAction.Reverted), direct: true, revertedEditor: editor);

        var edited = Assert.IsType<AccountFinancialMovementEditedDomainEvent>(Assert.Single(f.Account.Events));
        Assert.Equal(editor, edited.RevertedEditorUserId);
        Assert.Null(edited.PreviousDate);
    }

    [Fact]
    public async Task History_WithoutAPendingEvent_IsAProgrammingError()
    {
        var (f, movement) = await AddedAsync();

        _ = Assert.Throws<InvalidOperationException>(() => f.Account.RecordMovementHistory(movement, Entry(MovementEventAction.Edited)));
    }

    [Theory]
    [InlineData(true, typeof(AccountMovementAttachmentAddedDomainEvent))]
    [InlineData(false, typeof(AccountMovementAttachmentRemovedDomainEvent))]
    public async Task Attachment_RaisesItsOwnEvent(bool added, Type expected)
    {
        var (f, movement) = await AddedAsync();

        f.Account.RaiseAttachmentChanged(movement, added, Entry(MovementEventAction.AttachmentAdded), f.OwnerId);

        var raised = Assert.Single(f.Account.Events);
        Assert.IsType(expected, raised);
        Assert.Equal(expected.Name, raised.EventName);
        Assert.NotNull(((MovementDomainEvent)raised).MovementHistory);
    }

    [Fact]
    public async Task Import_RaisesOneEventForTheBatch_WithTheAccountHistory()
    {
        var (f, _) = await AddedAsync();

        f.Account.RaiseFinancialMovementsImported(Guid.NewGuid(), 3, 1, "statement.csv", f.OwnerId);

        var imported = Assert.IsType<AccountFinancialMovementsImportedDomainEvent>(Assert.Single(f.Account.Events));
        Assert.Equal("3|1", imported.AccountHistory!.Meta);
        Assert.Equal("statement.csv", imported.AccountHistory.Subject);
    }
}
