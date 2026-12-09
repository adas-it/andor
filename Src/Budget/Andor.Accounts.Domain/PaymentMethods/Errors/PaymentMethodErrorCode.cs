using Andor.Domain.Common.ValuesObjects;

namespace Andor.Accounts.Domain.PaymentMethods.Errors;

/// <summary>
/// Error messages for PaymentMethod domain operations.
/// </summary>
public static class PaymentMethodErrorMessages
{
    public const string MovementTypeCannotBeUndefined = "Movement type cannot be undefined.";
    public const string NameCannotBeNull = "Payment method name cannot be null or empty.";
    public const string InvalidKind = "Unknown payment method kind.";
    public const string InvalidCardDays = "A credit card needs a closing day and a due day between 1 and 31.";
    public const string InvalidLimit = "The card limit cannot be negative.";
    public const string InvalidColor = "The color must be #RRGGBB.";
    public const string InvalidLast4 = "The last digits must be exactly 4 numbers.";
}

/// <summary>
/// Error codes for PaymentMethod domain operations.
/// Codes in the 7000-7999 range.
/// </summary>
public sealed record PaymentMethodErrorCode
{
    // Validation errors (7000-7099)
    public static readonly DomainErrorCode MovementTypeCannotBeUndefined = DomainErrorCode.New(7_000);
    public static readonly DomainErrorCode NameCannotBeNull = DomainErrorCode.New(7_001);
    public static readonly DomainErrorCode InvalidKind = DomainErrorCode.New(7_002);
    public static readonly DomainErrorCode InvalidCardDays = DomainErrorCode.New(7_003);
    public static readonly DomainErrorCode InvalidLimit = DomainErrorCode.New(7_004);
    public static readonly DomainErrorCode InvalidColor = DomainErrorCode.New(7_005);
    public static readonly DomainErrorCode InvalidLast4 = DomainErrorCode.New(7_006);
}
