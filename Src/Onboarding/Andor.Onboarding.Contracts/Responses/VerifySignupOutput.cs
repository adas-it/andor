namespace Andor.Onboarding.Contracts.Responses;

/// <summary>
/// Result of a successful verification. <paramref name="PasswordSetupTicket"/> is returned only here, once, in clear;
/// Onboarding never persists or publishes it (only its SHA-256 travels on to Identity).
/// </summary>
public sealed record VerifySignupOutput(Guid UserId, string PasswordSetupTicket, DateTime ExpiresAt);
