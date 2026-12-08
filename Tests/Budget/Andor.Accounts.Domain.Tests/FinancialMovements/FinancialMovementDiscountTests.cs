using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementTypes;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

public class FinancialMovementDiscountTests
{
    private static readonly MovementDiscount StoreBalance = new(18.17m, DiscountKind.StoreBalance);

    [Fact]
    public async Task An_expense_keeps_the_amount_paid_and_the_discount_apart()
    {
        var f = await MovementFixture.CreateAsync();

        var movement = f.Created(f.Simple(23.09m, f.Card) with { Discount = StoreBalance });

        Assert.Equal(23.09m, movement.Value);
        Assert.Equal(StoreBalance, movement.Discount);
        Assert.Equal(41.26m, movement.GrossValue);
        Assert.Equal(23.09m, movement.CategoryParts().Sum(x => x.Value));
    }

    [Fact]
    public async Task Without_a_discount_there_is_no_price_on_the_receipt()
    {
        var f = await MovementFixture.CreateAsync();

        Assert.Null(f.Created(f.Simple()).GrossValue);
    }

    [Fact]
    public async Task Income_transfers_and_invoice_payments_have_no_discount()
    {
        var f = await MovementFixture.CreateAsync();
        MovementDetails[] refused =
        [
            f.Simple(sub: f.Salary),
            f.Simple(pm: f.Card) with { SubCategory = null, Type = MovementType.Transfer, TransferKind = TransferKind.CardCashAdvance },
            f.Simple(pm: f.InvoicePayment) with { SubCategory = null, InvoiceCard = f.Card, Invoice = new(2026, 9) },
        ];

        foreach (var details in refused)
        {
            var (result, movement) = f.Create(details with { Discount = StoreBalance });

            Assert.Null(movement);
            Assert.Contains(result.Errors, e => e.Error == FinancialMovementErrorCode.DiscountOnlyOnExpense);
        }
    }

    [Theory]
    [InlineData(0, DiscountKind.Coupon, false)]
    [InlineData(-1, DiscountKind.Coupon, false)]
    [InlineData(1.005, DiscountKind.Coupon, false)]
    [InlineData(1, (DiscountKind)0, false)]
    [InlineData(1, DiscountKind.Cashback, false)]
    [InlineData(1, DiscountKind.Promotion, true)]
    public async Task A_discount_with_a_wrong_value_kind_or_arrival_date_is_refused(double value, DiscountKind kind, bool dated)
    {
        var f = await MovementFixture.CreateAsync();
        var discount = new MovementDiscount((decimal)value, kind, dated ? new DateOnly(2026, 9, 21) : null);

        var (result, movement) = f.Create(f.Simple() with { Discount = discount });

        Assert.Null(movement);
        Assert.Contains(result.Errors, e => e.Error == FinancialMovementErrorCode.InvalidDiscount);
    }

    [Fact]
    public async Task Editing_without_the_discount_removes_it_and_a_refused_edit_keeps_it()
    {
        var f = await MovementFixture.CreateAsync();
        var movement = f.Created(f.Simple() with { Discount = StoreBalance });
        // a refused edit leaves its notifications on the instance, so it is tried on another one (each command reloads)
        var other = f.Created(f.Simple() with { Discount = StoreBalance });

        var refused = other.Update(f.Simple() with { Discount = new(0, DiscountKind.Coupon) }, f.OwnerId, MovementFixture.Now);
        var kept = other.Discount;
        var removed = movement.Update(f.Simple(), f.OwnerId, MovementFixture.Now);

        Assert.True(refused.IsFailure);
        Assert.Equal(StoreBalance, kept);
        Assert.True(removed.IsSuccess);
        Assert.Null(movement.Discount);
    }

    [Fact]
    public async Task The_history_records_the_discount_and_can_give_it_back()
    {
        var f = await MovementFixture.CreateAsync();
        var movement = f.Created(f.Simple() with { Discount = StoreBalance });
        var before = MovementState.Of(movement);

        movement.Update(f.Simple(), f.OwnerId, MovementFixture.Now);
        var diff = Assert.Single(MovementState.Diff(before, MovementState.Of(movement)), d => d.Field == "discount");

        Assert.Equal("18.17 store_balance", diff.From);
        Assert.Null(diff.To);
        Assert.Equal(StoreBalance, before.Discount());
        Assert.DoesNotContain(MovementState.Diff(null, MovementState.Of(movement)), d => d.Field == "discount");
    }

    [Theory]
    [InlineData(DiscountKind.Promotion, "promotion")]
    [InlineData(DiscountKind.Coupon, "coupon")]
    [InlineData(DiscountKind.StoreBalance, "store_balance")]
    [InlineData(DiscountKind.Cashback, "cashback")]
    public void Each_kind_has_its_code(DiscountKind kind, string code)
    {
        Assert.Equal(code, MovementDiscount.CodeOf(kind));
        Assert.Equal(kind, MovementDiscount.KindOf(code));
    }
}
