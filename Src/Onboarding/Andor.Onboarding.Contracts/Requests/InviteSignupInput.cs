namespace Andor.Onboarding.Contracts.Requests;

/// <summary>
/// <c>POST v1/onboarding/from-invite</c>: the token of the invite e-mail link, the name of the new user and the language.
/// The e-mail is the invited one, so no code is asked. <see cref="OptIn"/> is optional (missing = all false), as on verify.
/// No password: the browser sets it on Identity with the ticket returned, as after verify.
/// </summary>
public record InviteSignupInput(string? Token, string? Name, string? PreferredLanguage, OptIn? OptIn = null,
    string? Country = null);
