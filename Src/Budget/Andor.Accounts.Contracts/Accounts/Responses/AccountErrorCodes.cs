using Andor.Foundation.Contracts.Results;

namespace Andor.Accounts.Contracts.Accounts.Responses;

internal sealed record AccountErrorCodes : ApplicationErrorCode
{
    private AccountErrorCodes(int original) : base(original)
    {
    }

    public static readonly AccountErrorCodes NotFound = new(14_000);
    public static readonly AccountErrorCodes AccountValidation = new(14_001);
    public static readonly AccountErrorCodes CurrencyNotFound = new(14_002);
    public static readonly AccountErrorCodes PlanLimitReached = new(16_004);
    public static readonly AccountErrorCodes ConcurrentChange = new(16_005);
    public static readonly AccountErrorCodes NotMember = new(16_006);
}

public record AccountErrors
{
    public static ErrorModel AccountNotFound() => new(AccountErrorCodes.NotFound, "Account Not Found.");
    public static ErrorModel AccountValidation() => new(AccountErrorCodes.AccountValidation, "Account Validation.");
    public static ErrorModel CurrencyNotFound() => new(AccountErrorCodes.CurrencyNotFound, "Currency Not Found.");

    /// <summary>The plan of the budget's billing owner does not allow one more; the inner message names the limit.</summary>
    public static ErrorModel PlanLimitReached() => new(AccountErrorCodes.PlanLimitReached, "Plan limit reached.");

    public static ErrorModel ConcurrentChange() => new(AccountErrorCodes.ConcurrentChange, "Changed by another request. Try again.");

    public static ErrorModel NotMember() => new(AccountErrorCodes.NotMember, "User is not a member of this account.");
}
