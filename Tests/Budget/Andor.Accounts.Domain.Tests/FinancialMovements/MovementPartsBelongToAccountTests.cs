using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.FinancialMovements.Errors;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

/// <summary>A movement can only use the categories, sub-categories and payment methods of its own account.</summary>
public class MovementPartsBelongToAccountTests
{
    [Fact]
    public async Task AddingAMovementBuiltWithAnotherAccountsClassification_Fails_OnEveryPart()
    {
        var mine = await MovementFixture.CreateAsync();
        var theirs = await MovementFixture.CreateAsync();
        var (_, movement) = theirs.Create(theirs.Simple());

        var result = mine.Account.AddFinancialMovement(movement!, mine.OwnerId);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.SubCategoryNotInAccount));
        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.CategoryNotInAccount));
        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.PaymentMethodNotInAccount));
        Assert.Empty(mine.Account.Events.OfType<AccountFinancialMovementAddedDomainEvent>());
    }

    [Fact]
    public async Task ASplitMovementWithALineOfAnotherAccount_Fails()
    {
        var mine = await MovementFixture.CreateAsync();
        var theirs = await MovementFixture.CreateAsync();
        var (_, movement) = mine.Create(mine.Split((mine.Tv, 60), (theirs.Internet, 40)));

        var result = mine.Account.AddFinancialMovement(movement!, mine.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.SubCategoryNotInAccount));
    }

    [Fact]
    public async Task EditingAMovementWithAnotherAccountsPaymentMethod_Fails_AndRaisesNothing()
    {
        var mine = await MovementFixture.CreateAsync();
        var theirs = await MovementFixture.CreateAsync();
        var (_, movement) = mine.Create(mine.Simple());
        _ = mine.Account.AddFinancialMovement(movement!, mine.OwnerId);
        mine.Account.ClearEvents();
        _ = movement!.Update(mine.Simple(pm: theirs.Debit), mine.OwnerId, MovementFixture.Now);

        var result = mine.Account.EditFinancialMovement(movement, 95, movement.Status, mine.OwnerId, previousPaymentMethodId: mine.Debit.Id);

        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.PaymentMethodNotInAccount));
        Assert.Empty(mine.Account.Events.OfType<AccountFinancialMovementEditedDomainEvent>());
    }

    [Fact]
    public async Task EditingAMovementOfTheAccount_RaisesTheEditedEventWithThePreviousValues()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple(95));
        _ = f.Account.AddFinancialMovement(movement!, f.OwnerId);
        f.Account.ClearEvents();
        var previousStatus = movement!.Status;
        _ = movement.Update(f.Simple(120), f.OwnerId, MovementFixture.Now);

        var result = f.Account.EditFinancialMovement(movement, 95, previousStatus, f.OwnerId);

        Assert.True(result.IsSuccess);
        Assert.Single(f.Account.Events.OfType<AccountFinancialMovementEditedDomainEvent>());
    }

    [Fact]
    public async Task RemovingAMovement_MarksItDeletedByTheMemberAndRaisesTheRemovedEvent()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());
        _ = f.Account.AddFinancialMovement(movement!, f.OwnerId);
        f.Account.ClearEvents();

        var result = f.Account.RemoveFinancialMovement(movement!, f.OwnerId);

        Assert.True(result.IsSuccess);
        Assert.True(movement!.IsDeleted);
        Assert.Equal(f.OwnerId, movement.DeletedByUserId);
        Assert.Single(f.Account.Events.OfType<AccountFinancialMovementRemovedDomainEvent>());
    }

    [Fact]
    public async Task ANonMember_CannotAddEditOrRemoveMovements()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());
        var stranger = Guid.NewGuid();

        var add = f.Account.AddFinancialMovement(movement!, stranger);
        var remove = f.Account.RemoveFinancialMovement(movement!, stranger);

        Assert.True(add.IsFailure);
        Assert.True(remove.IsFailure);
        Assert.False(movement!.IsDeleted);
    }
}
