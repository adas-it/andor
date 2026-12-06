using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CashFlows;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.CashFlows;

/// <summary>A card cash advance enters the balance and its forecast, never the month's result.</summary>
public class CashFlowTransferTests
{
    [Fact]
    public void Transfer_RaisesTheBalance_NotTheResult()
    {
        var (_, cashFlow) = CashFlow.New(AccountId.New(), Year.Load(2026), Month.Load(9), 100m);

        cashFlow!.ApplyMovement(MovementType.MoneySpending, MovementStatus.Accomplished, 30m);
        cashFlow.ApplyMovement(MovementType.Transfer, MovementStatus.Accomplished, 500m);

        cashFlow.Transfers.Should().Be(500m);
        cashFlow.AccountBalance.Should().Be(570m);
        cashFlow.BalanceForecast.Should().Be(570m);
        cashFlow.MonthlyDeficitSurplus.Should().Be(-30m);
        cashFlow.MonthRevenues.Should().Be(0m);
        cashFlow.Expenses.Should().Be(30m);
    }

    [Fact]
    public void RemovedTransfer_GoesBackOut_AndAPlannedOneIsIgnored()
    {
        var (_, cashFlow) = CashFlow.New(AccountId.New(), Year.Load(2026), Month.Load(9), 0m);

        cashFlow!.ApplyMovement(MovementType.Transfer, MovementStatus.Accomplished, 500m);
        cashFlow.ApplyMovement(MovementType.Transfer, MovementStatus.Accomplished, -500m);
        cashFlow.ApplyMovement(MovementType.Transfer, MovementStatus.Expected, 80m);

        cashFlow.Transfers.Should().Be(0m);
        cashFlow.AccountBalance.Should().Be(0m);
    }
}
