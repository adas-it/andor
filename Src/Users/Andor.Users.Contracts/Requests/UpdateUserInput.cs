namespace Andor.Users.Contracts.Requests;

/// <summary>
/// <c>PUT v1/users</c>: the signed-in user's own profile. The e-mail is the login and is not changed here; other
/// fields the app may send (phone, birthday, avatar) are ignored.
/// </summary>
public record UpdateUserInput(
    string FirstName,
    string LastName,
    Guid? PreferredCurrencyId,
    Guid? PreferredLanguageId);
