namespace Andor.Users.Contracts.Requests;

/// <summary>
/// <c>PUT v1/users</c>: the signed-in user's own profile. Phone and birthday are replaced by what is sent (null clears
/// them). The e-mail is the login and is not changed here; the avatar is ignored. A missing
/// country (<c>BR</c>, <c>PT</c>, <c>ZZ</c>) keeps the current one.
/// </summary>
public record UpdateUserInput(
    string FirstName,
    string LastName,
    Guid? PreferredCurrencyId,
    Guid? PreferredLanguageId,
    string? Phone = null,
    DateOnly? Birthday = null,
    string? Country = null);
