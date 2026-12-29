using Andor.Accounts.Domain.MovementTypes;

namespace Andor.Accounts.Domain.FinancialMovements;

/// <summary>What a <see cref="MovementTypes.MovementType.Transfer"/> movement is (spec transferencias). Set on creation, never changed.</summary>
public enum TransferKind
{
    /// <summary>
    /// Card cash advance: the money enters the account balance and the debt goes to the card's invoice. Neither income
    /// nor expense; its fee is a separate expense (a child movement).
    /// </summary>
    CardCashAdvance = 1,

    /// <summary>Money moved from the account into an investment broker. Leaves the account balance; counts in savings budget area.</summary>
    InvestmentDeposit = 2,

    /// <summary>Money brought back from an investment broker to the account. Enters the account balance; reduces savings budget area.</summary>
    InvestmentWithdrawal = 3,
}

public static class TransferKindExtensions
{
    public static bool IsInvestment(this TransferKind? kind)
        => kind is TransferKind.InvestmentDeposit or TransferKind.InvestmentWithdrawal;

    /// <summary>Sign of a transfer on the account's cash balance: InvestmentDeposit leaves (-1), others enter (+1).</summary>
    public static decimal BalanceSign(this TransferKind? kind)
        => kind == TransferKind.InvestmentDeposit ? -1m : 1m;

    /// <summary>Signed effect of any movement on the account balance (excluding credit card purchases handled separately).</summary>
    public static decimal SignedBalanceDelta(MovementType type, TransferKind? transferKind, decimal value)
    {
        if (type == MovementType.MoneyDeposit)
            return value;
        if (type == MovementType.Transfer)
            return transferKind.BalanceSign() * value;
        return -value;
    }
}
