using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

public class MovementRulesTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(10.123)]
    public async Task Value_MustBePositiveWithAtMostTwoDecimals(decimal value)
    {
        var f = await MovementFixture.CreateAsync();

        var (result, movement) = f.Create(f.Simple(value));

        Assert.True(result.IsFailure);
        Assert.Null(movement);
        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.ValueMustBeGreaterThanZero));
    }

    [Fact]
    public async Task Date_MoreThanFiveYearsAhead_Fails()
    {
        var f = await MovementFixture.CreateAsync();

        var (result, _) = f.Create(f.Simple(date: DateTime.UtcNow.AddYears(5).AddDays(10)));

        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.DateCannotBeTooFarInFuture));
    }

    [Fact]
    public async Task Name_LongerThanTheLimit_Fails()
    {
        var f = await MovementFixture.CreateAsync();
        var details = f.Simple() with { Name = new string('n', FinancialMovement.NameMaxLength + 1) };

        var (result, _) = f.Create(details);

        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.NameRequired));
    }

    [Fact]
    public async Task Name_IsTrimmedAndAnEmptyDescriptionIsDropped()
    {
        var f = await MovementFixture.CreateAsync();

        var (result, movement) = f.Create(f.Simple() with { Name = "  Rent  ", Description = "   " });

        Assert.True(result.IsSuccess);
        Assert.Equal("Rent", movement!.Name);
        Assert.Null(movement.Description);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(0, 12)]
    [InlineData(13, 12)]
    [InlineData(1, 121)]
    public async Task Installment_OutsideTheAllowedRange_Fails(int number, int total)
    {
        var f = await MovementFixture.CreateAsync();
        var details = f.Simple() with { Installment = new MovementInstallment(number, total, Guid.NewGuid()) };

        var (result, _) = f.Create(details);

        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.InvalidInstallment));
    }

    [Fact]
    public async Task Installment_WithinTheRange_IsKept()
    {
        var f = await MovementFixture.CreateAsync();
        var group = Guid.NewGuid();

        var (result, movement) = f.Create(f.Simple() with { Installment = new MovementInstallment(3, 12, group) });

        Assert.True(result.IsSuccess);
        Assert.Equal(3, movement!.Installment!.Number);
        Assert.Equal(group, movement.Installment.GroupId);
    }

    [Fact]
    public async Task Update_WithInvalidValues_KeepsTheMovementAsItWas()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple(95));

        var result = movement!.Update(f.Simple(-1) with { Name = "Other" }, f.OwnerId, MovementFixture.Now.AddHours(1));

        Assert.True(result.IsFailure);
        Assert.Equal(95, movement.Value);
        Assert.Equal("MEO", movement.Name);
        Assert.Null(movement.UpdatedByUserId);
    }

    [Fact]
    public async Task Update_TurningASimpleMovementIntoASplitOne_ReplacesTheSubCategoryByLines()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple(100));

        var result = movement!.Update(f.Split((f.Tv, 60), (f.Internet, 40)), f.OwnerId, MovementFixture.Now);

        Assert.True(result.IsSuccess);
        Assert.Null(movement.SubCategory);
        Assert.Equal(2, movement.Lines.Count);
    }

    [Fact]
    public async Task Update_WithInvalidLines_RestoresThePreviousLines()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Split((f.Tv, 60), (f.Internet, 40)));

        var result = movement!.Update(f.Split((f.Tv, 60), (f.Internet, 10)) with { Value = 100 }, f.OwnerId, MovementFixture.Now);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.LinesMustAddUp));
        Assert.Equal(new[] { 60m, 40m }, movement.Lines.Select(l => l.Value).Order().Reverse().ToArray());
    }

    [Fact]
    public async Task CategoryParts_OfASimpleMovement_IsItsSubCategoryWithTheWholeValue()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple(95));

        var part = Assert.Single(movement!.CategoryParts());

        Assert.Equal(f.Tv.Id, part.SubCategory.Id);
        Assert.Equal(95m, part.Value);
    }

    [Fact]
    public async Task CategoryParts_OfASplitMovement_AreItsLines()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Split((f.Tv, 60), (f.Internet, 40)));

        var parts = movement!.CategoryParts().ToList();

        Assert.Equal(2, parts.Count);
        Assert.Equal(100m, parts.Sum(p => p.Value));
    }

    [Fact]
    public async Task MarkRealized_OfAnExpectedMovement_AccomplishesItAndRecordsTheEditor()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple() with { Status = MovementStatus.Expected });
        var at = MovementFixture.Now.AddDays(1);

        var changed = movement!.MarkRealized(f.OwnerId, at);

        Assert.True(changed);
        Assert.Equal(MovementStatus.Accomplished, movement.Status);
        Assert.Equal(f.OwnerId, movement.UpdatedByUserId);
        Assert.Equal(at, movement.UpdatedAt);
    }

    [Fact]
    public async Task MarkRealized_WhenAlreadyAccomplished_ChangesNothing()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());

        var changed = movement!.MarkRealized(f.OwnerId, MovementFixture.Now.AddDays(1));

        Assert.False(changed);
        Assert.Null(movement.UpdatedByUserId);
    }

    [Fact]
    public async Task MarkRealized_WithoutAnAuthor_KeepsTheLastEditor()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple() with { Status = MovementStatus.Expected });

        _ = movement!.MarkRealized(null, MovementFixture.Now);

        Assert.Equal(MovementStatus.Accomplished, movement.Status);
        Assert.Null(movement.UpdatedByUserId);
    }

    [Fact]
    public async Task RestoreFromTrash_OfAMovementThatIsNotDeleted_Fails()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());

        var result = movement!.RestoreFromTrash(f.OwnerId, MovementFixture.Now);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.NotDeleted));
    }

    [Fact]
    public async Task RestoreFromTrash_AfterTheWindow_Fails_AndWithinIt_ClearsTheDeletion()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, late) = f.Create(f.Simple());
        _ = late!.Delete(f.OwnerId, MovementFixture.Now);
        var (_, inTime) = f.Create(f.Simple());
        _ = inTime!.Delete(f.OwnerId, MovementFixture.Now);

        var tooLate = late.RestoreFromTrash(f.OwnerId, MovementFixture.Now.AddDays(31));
        var restored = inTime.RestoreFromTrash(f.OwnerId, MovementFixture.Now.AddDays(10));

        Assert.Contains(tooLate.Errors, e => e.Error.Equals(FinancialMovementErrorCode.RestoreWindowOver));
        Assert.True(late.IsDeleted);
        Assert.True(restored.IsSuccess);
        Assert.False(inTime.IsDeleted);
        Assert.Null(inTime.DeletedAt);
        Assert.Null(inTime.DeletedByUserId);
    }

    [Fact]
    public async Task SoftDelete_ThenRestore_BringsTheMovementBack()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());

        _ = movement!.SoftDelete();
        Assert.True(movement.IsDeleted);
        Assert.NotNull(movement.DeletedAt);

        _ = movement.Restore();

        Assert.False(movement.IsDeleted);
        Assert.Null(movement.DeletedAt);
    }

    [Fact]
    public async Task SplitLines_OfADifferentTypeThanTheMovement_Fail()
    {
        var f = await MovementFixture.CreateAsync();

        var (result, _) = f.Create(f.Split((f.Tv, 60), (f.Salary, 40)));

        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.LinesMixTypes));
    }

    [Fact]
    public async Task CardPurchase_IsAnExpenseThatStaysOutOfTheBalanceButCountsInCategories()
    {
        var f = await MovementFixture.CreateAsync();

        var (_, movement) = f.Create(f.Simple(pm: f.Card));

        Assert.Equal(MovementType.MoneySpending, movement!.Type);
        Assert.False(movement.AffectsBalance);
        Assert.True(movement.CountsInCategories);
        Assert.NotNull(movement.InvoiceYear);
    }
}
