using Andor.Foundation.Domain.ValuesObjects;
using Andor.Foundation.Domain.Events;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>The balance the account started from changed.</summary>
public sealed record AccountOpeningBalanceSetDomainEvent : DomainEvent
{
    public decimal OpeningBalance { get; init; }
}

public partial class Account
{
    private const decimal MaximumOpeningBalance = 999_999_999_999m;

    /// <summary>The money the account had before its first movement; negative when it started overdrawn.</summary>
    public decimal OpeningBalance { get; private set; }

    public DomainResult SetOpeningBalance(decimal value, Guid userId)
    {
        ValidateMember(userId);

        if (value is < -MaximumOpeningBalance or > MaximumOpeningBalance)
        {
            AddNotification(nameof(OpeningBalance), "The opening balance is out of range.", Errors.AccountErrorCode.InvalidOpeningBalance);
        }

        var result = Validate();
        if (result.IsFailure)
        {
            return result;
        }

        OpeningBalance = decimal.Round(value, 2);
        LastUpdate = DateTime.UtcNow;
        RaiseDomainEvent(new AccountOpeningBalanceSetDomainEvent
        {
            Id = Id.Value,
            EventName = nameof(AccountOpeningBalanceSetDomainEvent),
            UserId = userId,
            OpeningBalance = OpeningBalance,
        });
        return result;
    }
}
