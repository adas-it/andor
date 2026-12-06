using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CashFlows;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.CashFlows;

public class CashFlowTests
{
    private static CashFlow NewCashFlow(decimal openingBalance = 0m, int year = 2026, int month = 3)
    {
        var (result, cashFlow) = CashFlow.New(AccountId.New(), Year.Load(year), Month.Load(month), openingBalance);
        Assert.True(result.IsSuccess);
        return cashFlow!;
    }

    [Fact]
    public void New_StartsWithTheOpeningBalanceAndAPeriodKeyOfYearAndMonth()
    {
        var cashFlow = NewCashFlow(openingBalance: 250m, year: 2026, month: 3);

        Assert.Equal(202603, cashFlow.PeriodKey.Value);
        Assert.Equal(250m, cashFlow.FinalBalancePreviousMonth);
        Assert.Equal(250m, cashFlow.AccountBalance);
        Assert.Equal(0m, cashFlow.MonthRevenues);
        Assert.Equal(0m, cashFlow.Expenses);
    }

    [Fact]
    public void AccomplishedDeposit_RaisesTheMonthRevenuesAndTheBalance()
    {
        var cashFlow = NewCashFlow(100m);

        cashFlow.ApplyMovement(MovementType.MoneyDeposit, MovementStatus.Accomplished, 400m);

        Assert.Equal(400m, cashFlow.MonthRevenues);
        Assert.Equal(500m, cashFlow.RevenuesBalance);
        Assert.Equal(500m, cashFlow.AccountBalance);
        Assert.Equal(0m, cashFlow.ForecastUpcomingRevenues);
    }

    [Fact]
    public void AccomplishedSpending_RaisesTheExpensesAndLowersTheBalance()
    {
        var cashFlow = NewCashFlow(100m);

        cashFlow.ApplyMovement(MovementType.MoneySpending, MovementStatus.Accomplished, 30m);

        Assert.Equal(30m, cashFlow.Expenses);
        Assert.Equal(70m, cashFlow.AccountBalance);
        Assert.Equal(0m, cashFlow.ForecastExpenses);
    }

    [Fact]
    public void ExpectedMovements_AreForecastsAndDoNotMoveTheAccountBalance()
    {
        var cashFlow = NewCashFlow(100m);

        cashFlow.ApplyMovement(MovementType.MoneyDeposit, MovementStatus.Expected, 200m);
        cashFlow.ApplyMovement(MovementType.MoneySpending, MovementStatus.Expected, 50m);

        Assert.Equal(200m, cashFlow.ForecastUpcomingRevenues);
        Assert.Equal(50m, cashFlow.ForecastExpenses);
        Assert.Equal(100m, cashFlow.AccountBalance);
        Assert.Equal(250m, cashFlow.BalanceForecast);
        Assert.Equal(150m, cashFlow.MonthlyDeficitSurplus);
    }

    [Fact]
    public void ApplyingTheNegativeValue_ReversesTheMovement()
    {
        var cashFlow = NewCashFlow();
        cashFlow.ApplyMovement(MovementType.MoneyDeposit, MovementStatus.Accomplished, 80m);

        cashFlow.ApplyMovement(MovementType.MoneyDeposit, MovementStatus.Accomplished, -80m);

        Assert.Equal(0m, cashFlow.MonthRevenues);
        Assert.Equal(0m, cashFlow.AccountBalance);
    }

    [Fact]
    public void SetFinalBalancePreviousMonth_ReAnchorsTheOpeningBalanceAndKeepsTheMonthsMovements()
    {
        var cashFlow = NewCashFlow(100m);
        cashFlow.ApplyMovement(MovementType.MoneyDeposit, MovementStatus.Accomplished, 50m);
        cashFlow.ApplyMovement(MovementType.MoneySpending, MovementStatus.Accomplished, 20m);

        cashFlow.SetFinalBalancePreviousMonth(1_000m);

        Assert.Equal(1_000m, cashFlow.FinalBalancePreviousMonth);
        Assert.Equal(1_030m, cashFlow.AccountBalance);
    }

    [Fact]
    public void ABalanceThatMovesThroughMonths_IsConsistentWhenChainedByTheirClosingBalance()
    {
        var march = NewCashFlow(0m, month: 3);
        var april = NewCashFlow(0m, month: 4);
        march.ApplyMovement(MovementType.MoneyDeposit, MovementStatus.Accomplished, 300m);

        april.SetFinalBalancePreviousMonth(march.AccountBalance);
        april.ApplyMovement(MovementType.MoneySpending, MovementStatus.Accomplished, 120m);

        Assert.Equal(180m, april.AccountBalance);
    }
}
