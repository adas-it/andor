using System.Text.Json.Serialization;

namespace Andor.Onboarding.Contracts.Requests;

/// <summary>
/// Confirms the e-mail code. Deliberately carries no password: the browser sets it directly on Identity
/// (<c>POST api/account/initial-password</c>) with the one-time ticket returned by this call.
/// Unknown members are rejected so an outdated client that still sends a password gets 400 instead of silently
/// having it ignored.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record VerifySignupInput(string Email, string Code, string PreferredLanguage, OptIn OptIn,
    string? Country = null);

public record OptIn(bool Marketing, bool TermsAndConditions, bool PrivacyPolicy);
