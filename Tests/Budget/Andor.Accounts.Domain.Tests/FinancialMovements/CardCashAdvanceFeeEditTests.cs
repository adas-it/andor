using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.Errors;
using Andor.Accounts.Domain.MovementTypes;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

public class CardCashAdvanceFeeEditTests
{
    private static async Task<(MovementFixture F, FinancialMovement Advance, FinancialMovement Fee)> CreateAsync()
    {
        var f = await MovementFixture.CreateAsync();
        var advance = f.Created(f.Simple(500m, f.Card) with
        {
            SubCategory = null, Type = MovementType.Transfer, TransferKind = TransferKind.CardCashAdvance,
        });
        var fee = f.Created(f.Simple(21.84m, f.Card));
        Assert.True(f.Account.AddCardCashAdvance(advance, fee, f.OwnerId).IsSuccess);
        return (f, advance, fee);
    }

    [Fact]
    public async Task A_fee_follows_the_date_and_invoice_of_its_advance()
    {
        var (f, advance, fee) = await CreateAsync();
        var earlier = MovementFixture.Now.AddDays(-5);
        Assert.True(f.Account.ReviseFinancialMovement(advance, f.Simple(500m, f.Card, earlier) with
        {
            SubCategory = null, Type = MovementType.Transfer, TransferKind = TransferKind.CardCashAdvance,
        }, f.OwnerId, MovementFixture.Now).IsSuccess);

        var moved = Account.FeeFollowing(f.Simple(21.84m, f.Card), advance);
        Assert.True(f.Account.ReviseFinancialMovement(fee, moved, f.OwnerId, MovementFixture.Now).IsSuccess);

        Assert.Equal(advance.Date, fee.Date);
        Assert.Equal((advance.InvoiceYear, advance.InvoiceMonth), (fee.InvoiceYear, fee.InvoiceMonth));
        Assert.Equal(21.84m, fee.Value);
    }

    [Fact]
    public async Task The_fee_itself_cannot_be_moved()
    {
        var (f, _, fee) = await CreateAsync();

        foreach (var details in new[]
                 {
                     f.Simple(21.84m, f.Card, MovementFixture.Now.AddDays(-1)),
                     f.Simple(21.84m, f.Debit),
                     f.Simple(21.84m, f.Card) with { Invoice = new(2027, 1) },
                 })
        {
            var result = f.Account.ValidateFeeEdit(fee, details);

            Assert.Contains(result.Errors, e => e.Error == FinancialMovementErrorCode.TransferFeeFollowsAdvance);
        }
    }

    [Fact]
    public async Task The_value_and_the_name_of_the_fee_can_change()
    {
        var (f, _, fee) = await CreateAsync();

        var result = f.Account.ValidateFeeEdit(fee, f.Simple(30m, f.Card) with { Name = "TAXA" });

        Assert.True(result.IsSuccess);
    }
}
