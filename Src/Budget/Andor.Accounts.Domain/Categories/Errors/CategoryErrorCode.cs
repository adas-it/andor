using Andor.Domain.Common.ValuesObjects;

namespace Andor.Accounts.Domain.Categories.Errors;

/// <summary>
/// Error messages for Category domain operations.
/// </summary>
public static class CategoryErrorMessages
{
    public const string MovementTypeCannotBeUndefined = "Movement type cannot be undefined.";
    public const string NameCannotBeNull = "Category name cannot be null or empty.";
    public const string InvalidAvatar = "Unknown icon.";
    public const string InvalidColor = "The color must be #RRGGBB.";
}

/// <summary>
/// Error codes for Category domain operations.
/// Codes in the 6000-6999 range.
/// </summary>
public sealed record CategoryErrorCode
{
    // Validation errors (6000-6099)
    public static readonly DomainErrorCode MovementTypeCannotBeUndefined = DomainErrorCode.New(6_000);
    public static readonly DomainErrorCode NameCannotBeNull = DomainErrorCode.New(6_001);
    public static readonly DomainErrorCode InvalidAvatar = DomainErrorCode.New(6_002);
    public static readonly DomainErrorCode InvalidColor = DomainErrorCode.New(6_003);
}
