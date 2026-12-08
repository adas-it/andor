using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

public class MovementAuditTests
{
    [Fact]
    public async Task Create_RecordsAuthorAndOrigin()
    {
        var f = await MovementFixture.CreateAsync();

        var (_, movement) = FinancialMovement.Create(Andor.Accounts.Domain.FinancialMovements.ValueObjects.FinancialMovementId.New(),
            f.Simple(), f.Account, f.OwnerId, MovementFixture.Now, MovementOrigin.PdfImportAi, "fatura-meo.pdf");

        Assert.Equal(f.OwnerId, movement!.CreatedByUserId);
        Assert.Equal(MovementFixture.Now, movement.CreatedAt);
        Assert.Equal(MovementOrigin.PdfImportAi, movement.Origin);
        Assert.Equal("fatura-meo.pdf", movement.OriginDetail);
        Assert.False(movement.EditedByOther);
    }

    [Fact]
    public async Task EditByAnotherMember_IsEditedByOther()
    {
        var f = await MovementFixture.CreateAsync();
        var editor = Guid.NewGuid();
        _ = f.Account.LinkMember(new User { Id = editor }, PermissionType.Editor, f.OwnerId);
        var (_, movement) = f.Create(f.Simple());
        _ = f.Account.AddFinancialMovement(movement!, f.OwnerId);

        var result = f.Account.ReviseFinancialMovement(movement!, f.Simple(100), editor, MovementFixture.Now.AddHours(1));

        Assert.True(result.IsSuccess);
        Assert.Equal(editor, movement!.UpdatedByUserId);
        Assert.True(movement.EditedByOther);
    }

    [Fact]
    public async Task Edit_RaisesASingleEditedEvent_WithThePreviousBucketAcrossMonths()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());
        _ = f.Account.AddFinancialMovement(movement!, f.OwnerId);
        f.Account.ClearEvents();

        _ = f.Account.ReviseFinancialMovement(movement!, f.Simple(100), f.OwnerId, MovementFixture.Now);
        Assert.Single(f.Account.Events.OfType<AccountFinancialMovementEditedDomainEvent>());
        f.Account.ClearEvents();

        _ = f.Account.ReviseFinancialMovement(movement!, f.Simple(100, date: MovementFixture.Now.AddMonths(1)), f.OwnerId, MovementFixture.Now);
        var moved = Assert.IsType<AccountFinancialMovementEditedDomainEvent>(Assert.Single(f.Account.Events));
        Assert.Equal(9, moved.PreviousDate!.Value.Month);
        Assert.Equal(10, moved.Date.Month);
        Assert.True(moved.PreviousAffectsBalance);
    }

    [Fact]
    public async Task Delete_RecordsWhoAndWhen_AndRestoreWithin30Days()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());
        _ = movement!.Delete(f.OwnerId, MovementFixture.Now);

        Assert.Equal(f.OwnerId, movement.DeletedByUserId);
        Assert.Equal(MovementFixture.Now.AddDays(30), movement.PurgeAt);

        var restored = f.Account.RestoreFinancialMovement(movement, f.OwnerId, MovementFixture.Now.AddDays(29));
        Assert.True(restored.IsSuccess);
        Assert.False(movement.IsDeleted);
        Assert.Null(movement.DeletedAt);
    }

    [Fact]
    public async Task Restore_After30Days_Fails()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());
        _ = movement!.Delete(f.OwnerId, MovementFixture.Now);

        var result = f.Account.RestoreFinancialMovement(movement, f.OwnerId, MovementFixture.Now.AddDays(31));

        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.RestoreWindowOver));
        Assert.True(movement.IsDeleted);
    }

    [Fact]
    public async Task History_DiffsTheDisplayedFields()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());
        var before = MovementState.Of(movement!);
        _ = movement!.Update(f.Simple(100, sub: f.Internet) with { Name = "MEO FIBRA" }, f.OwnerId, MovementFixture.Now);

        var diffs = MovementState.Diff(before, MovementState.Of(movement));

        Assert.Equal(["value", "name", "subCategory"], diffs.Select(d => d.Field).ToArray());
        Assert.Equal("95.00", diffs[0].From);
        Assert.Equal("100.00", diffs[0].To);
        Assert.Equal("Internet", diffs[2].To);
    }

    [Fact]
    public async Task History_OnCreation_OnlyTheFilledFields()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());

        var diffs = MovementState.Diff(null, MovementState.Of(movement!));

        Assert.All(diffs, d => Assert.Null(d.From));
        Assert.DoesNotContain(diffs, d => d.Field == "description");
    }
}
