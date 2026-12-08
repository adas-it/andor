using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

public class FinancialMovementCashbackTests
{
    private static readonly DateTime Now = MovementFixture.Now;

    private static MovementDiscount Back(MovementDetails details, decimal value = 80m, int days = 1)
        => new(value, DiscountKind.Cashback, DateOnly.FromDateTime(details.Date).AddDays(days));

    private static MovementDetails Financing(MovementFixture f)
    {
        var details = f.Simple(524m) with { Date = Now, Status = MovementStatus.Accomplished };
        return details with { Discount = Back(details) };
    }

    [Fact]
    public async Task Needs_an_arrival_day_not_before_the_purchase_and_not_more_than_was_paid()
    {
        var f = await MovementFixture.CreateAsync();
        var details = Financing(f);
        MovementDiscount[] refused =
        [
            new(80m, DiscountKind.Cashback),
            Back(details, days: -1),
            Back(details, value: 524.01m),
        ];

        foreach (var discount in refused)
        {
            var (result, movement) = f.Create(details with { Discount = discount });

            Assert.Null(movement);
            Assert.Contains(result.Errors, e => e.Error == FinancialMovementErrorCode.InvalidDiscount);
        }
    }

    [Fact]
    public async Task Creates_a_planned_credit_that_is_not_income()
    {
        var f = await MovementFixture.CreateAsync();
        var purchase = f.Created(Financing(f));

        var sync = f.Account.SyncCashbackCredit(purchase, null, f.OwnerId, Now);

        Assert.True(sync.Result.IsSuccess);
        Assert.Equal(CashbackChange.Created, sync.Change);
        var credit = sync.Credit!;
        Assert.Equal(purchase.Id, credit.ParentMovementId);
        Assert.Equal(80m, credit.Value);
        Assert.Equal(purchase.Date.Date.AddDays(1), credit.Date.Date);
        Assert.Equal(MovementStatus.Expected, credit.Status);
        Assert.Equal(MovementType.MoneyDeposit, credit.Type);
        Assert.Equal(MovementType.MoneySpending, credit.ResultType);
        Assert.Equal(-80m, credit.ResultValue);
        Assert.Equal(purchase.SubCategoryId, credit.SubCategoryId);
        Assert.Equal(524m, purchase.Value);
        Assert.Null(purchase.GrossValue);
        Assert.Equal(444m, purchase.CategoryParts().Concat(credit.CategoryParts()).Sum(x => x.Value));
    }

    [Fact]
    public async Task A_card_purchase_gets_the_money_in_the_account_not_on_the_invoice()
    {
        var f = await MovementFixture.CreateAsync();
        var details = Financing(f);
        var purchase = f.Created(details with { PaymentMethod = f.Card });

        var credit = f.Account.SyncCashbackCredit(purchase, null, f.OwnerId, Now).Credit!;

        Assert.False(credit.IsOnCardInvoice);
        Assert.True(credit.AffectsBalance);
        Assert.Null(credit.InvoiceMonth);
    }

    [Fact]
    public async Task Is_born_realized_when_the_day_has_come()
    {
        var f = await MovementFixture.CreateAsync();
        var details = Financing(f);
        var purchase = f.Created(details with { Discount = Back(details, days: 0) });

        var credit = f.Account.SyncCashbackCredit(purchase, null, f.OwnerId, Now).Credit!;

        Assert.Equal(MovementStatus.Accomplished, credit.Status);
    }

    [Fact]
    public async Task Follows_the_edits_of_the_purchase()
    {
        var f = await MovementFixture.CreateAsync();
        var details = Financing(f);
        var purchase = f.Created(details);
        var credit = f.Account.SyncCashbackCredit(purchase, null, f.OwnerId, Now).Credit!;

        var same = f.Account.SyncCashbackCredit(purchase, credit, f.OwnerId, Now);
        purchase.Update(details with { Discount = Back(details, value: 50m, days: 3) }, f.OwnerId, Now);
        var revised = f.Account.SyncCashbackCredit(purchase, credit, f.OwnerId, Now);
        var (value, day) = (credit.Value, credit.Date.Date);
        purchase.Update(details with { Discount = null }, f.OwnerId, Now);
        var removed = f.Account.SyncCashbackCredit(purchase, credit, f.OwnerId, Now);

        Assert.Equal(CashbackChange.None, same.Change);
        Assert.Equal(CashbackChange.Revised, revised.Change);
        Assert.Equal(50m, value);
        Assert.Equal(purchase.Date.Date.AddDays(3), day);
        Assert.Equal(CashbackChange.Removed, removed.Change);
        Assert.True(credit.IsDeleted);
        Assert.Equal(MovementType.MoneyDeposit, credit.Type);
    }

    [Fact]
    public async Task Goes_to_the_trash_and_comes_back_with_the_purchase()
    {
        var f = await MovementFixture.CreateAsync();
        var purchase = f.Created(Financing(f));
        var credit = f.Account.SyncCashbackCredit(purchase, null, f.OwnerId, Now).Credit!;

        var (deleted, withIt) = f.Account.RemoveFinancialMovementWithChildren(purchase, f.OwnerId, [credit]);
        var gone = credit.IsDeleted;
        var (restored, back) = f.Account.RestoreFinancialMovementWithChildren(purchase, f.OwnerId, purchase.DeletedAt!.Value, null, [credit]);

        Assert.True(deleted.IsSuccess);
        Assert.Same(credit, Assert.Single(withIt));
        Assert.True(gone);
        Assert.True(restored.IsSuccess);
        Assert.Same(credit, Assert.Single(back));
        Assert.False(credit.IsDeleted);
    }

    [Fact]
    public async Task The_history_keeps_the_arrival_day()
    {
        var f = await MovementFixture.CreateAsync();
        var details = Financing(f);
        var purchase = f.Created(details);

        var state = MovementState.Of(purchase);

        Assert.Equal(details.Discount, state.Discount());
        var diff = Assert.Single(MovementState.Diff(null, state), d => d.Field == "discount");
        Assert.Equal($"80.00 cashback {details.Discount!.ExpectedAt:yyyy-MM-dd}", diff.To);
    }
}
