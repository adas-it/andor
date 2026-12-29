using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementTypes;
using FluentAssertions;

namespace Andor.Accounts.Domain.Tests.FinancialMovements;

public class TransferKindTests
{
    [Theory]
    [InlineData(TransferKind.CardCashAdvance, false, 1, 100)]
    [InlineData(TransferKind.InvestmentDeposit, true, -1, -100)]
    [InlineData(TransferKind.InvestmentWithdrawal, true, 1, 100)]
    public void TransferKindExtensions_ComputesInvestmentFlagAndSignedBalanceDelta(
        TransferKind kind,
        bool expectedIsInvestment,
        decimal expectedSign,
        decimal expectedSignedDelta)
    {
        TransferKind? nullable = kind;
        nullable.IsInvestment().Should().Be(expectedIsInvestment);
        nullable.BalanceSign().Should().Be(expectedSign);
        TransferKindExtensions.SignedBalanceDelta(MovementType.Transfer, nullable, 100m).Should().Be(expectedSignedDelta);
    }
}
