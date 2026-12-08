using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;
using Andor.Onboarding.Domain.ValueObjects;

namespace Andor.Onboarding.Application.Commands;

// Only the SHA-256 of the password setup ticket reaches the actor system and the published event; the ticket itself is
// returned to the browser by SignupCommandsService and never stored. No password travels through Onboarding.
public record VerifySignupCommand(SignupRequestId Id, string Code, Guid UserId, string PasswordSetupTicketHash,
    DateTime PasswordSetupTicketExpiresAt, string PreferredLanguage, bool MarketingOptIn, bool TermsAndConditionsAccepted,
    bool PrivacyPolicyAccepted, ApplicationUser CurrentUser, CancellationToken CancellationToken,
    string? Country = null) : ICommands<SignupRequestId>;
