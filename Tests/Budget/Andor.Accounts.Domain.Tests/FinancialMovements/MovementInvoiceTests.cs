using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

public class MovementInvoiceTests
{
    [Theory]
    [InlineData(17, 9)]
    [InlineData(18, 9)]
    [InlineData(19, 10)]
    public async Task CardPurchase_FallsInTheInvoiceByTheClosingDay(int day, int month)
    {
        var f = await MovementFixture.CreateAsync();

        var (result, movement) = f.Create(f.Simple(pm: f.Card, date: new DateTime(2026, 9, day, 10, 0, 0, DateTimeKind.Utc)));

        Assert.True(result.IsSuccess);
        Assert.Equal(2026, movement!.InvoiceYear);
        Assert.Equal(month, movement.InvoiceMonth);
        Assert.False(movement.AffectsBalance);
        Assert.True(movement.CountsInCategories);
    }

    [Fact]
    public async Task CardPurchase_InvoiceChosenByHand_IsKept()
    {
        var f = await MovementFixture.CreateAsync();

        var (_, movement) = f.Create(f.Simple(pm: f.Card) with { Invoice = new InvoicePeriod.Invoice(2026, 11) });

        Assert.Equal(11, movement!.InvoiceMonth);
    }

    [Fact]
    public async Task CardPurchase_StatusFollowsTheDate()
    {
        var f = await MovementFixture.CreateAsync();

        var (_, past) = f.Create(f.Simple(pm: f.Card) with { Status = MovementStatus.Expected });
        var (_, future) = f.Create(f.Simple(pm: f.Card, date: MovementFixture.Now.AddMonths(1)));

        Assert.Equal(MovementStatus.Accomplished, past!.Status);
        Assert.Equal(MovementStatus.Expected, future!.Status);
    }

    [Fact]
    public async Task InvoicePayment_HasNoCategory_AndPointsToTheCardAndMonth()
    {
        var f = await MovementFixture.CreateAsync();
        var details = new MovementDetails(MovementFixture.Now, "PAGAMENTO FATURA NUBANK", null, 412.30m, f.InvoicePayment,
            MovementStatus.Expected, Invoice: new InvoicePeriod.Invoice(2026, 9), InvoiceCard: f.Card);

        var (result, movement) = f.Create(details);

        Assert.True(result.IsSuccess);
        Assert.Equal(MovementType.MoneySpending, movement!.Type);
        Assert.Equal(f.Card.Id, movement.InvoiceCardId);
        Assert.True(movement.AffectsBalance);
        Assert.False(movement.CountsInCategories);
        Assert.Empty(movement.CategoryParts());
    }

    [Fact]
    public async Task InvoicePayment_WithACategory_OrWithoutCard_Fails()
    {
        var f = await MovementFixture.CreateAsync();
        var base_ = new MovementDetails(MovementFixture.Now, "FATURA", null, 10, f.InvoicePayment, null,
            Invoice: new InvoicePeriod.Invoice(2026, 9), InvoiceCard: f.Card);

        Assert.Contains(f.Create(base_ with { SubCategory = f.Tv }).Item1.Errors, e => e.Error.Equals(FinancialMovementErrorCode.InvoicePaymentShape));
        Assert.Contains(f.Create(base_ with { InvoiceCard = null }).Item1.Errors, e => e.Error.Equals(FinancialMovementErrorCode.InvoicePaymentShape));
    }

    [Fact]
    public async Task DeactivatedPaymentMethod_CannotBeUsedInANewMovement()
    {
        var f = await MovementFixture.CreateAsync();
        _ = f.Account.SetPaymentMethodActive(f.Debit.Id, false, f.OwnerId);
        var (_, movement) = f.Create(f.Simple());

        var result = f.Account.AddFinancialMovement(movement!, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(FinancialMovementErrorCode.PaymentMethodInactive));
    }

    [Fact]
    public async Task DeactivatedPaymentMethod_CanStayOnAnEditedMovement()
    {
        var f = await MovementFixture.CreateAsync();
        var (_, movement) = f.Create(f.Simple());
        _ = f.Account.AddFinancialMovement(movement!, f.OwnerId);
        _ = f.Account.SetPaymentMethodActive(f.Debit.Id, false, f.OwnerId);
        f.Classification.Reset();

        var result = f.Account.ReviseFinancialMovement(movement!, f.Simple(120), f.OwnerId, MovementFixture.Now);

        Assert.True(result.IsSuccess);
        Assert.Equal(120, movement!.Value);
    }
}
