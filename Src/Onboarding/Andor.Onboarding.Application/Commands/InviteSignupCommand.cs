using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Onboarding.Domain;
using Andor.Onboarding.Domain.ValueObjects;

namespace Andor.Onboarding.Application.Commands;

/// <summary>Sign-up from an invite link: creates (or completes) the verified sign-up of the invited e-mail.</summary>
public record InviteSignupCommand(SignupRequestId Id, Name Name, string Email, string PreferredLanguage, InviteSignup Invite,
    DateTime UtcNow, ApplicationUser CurrentUser, CancellationToken CancellationToken) : ICommands<SignupRequestId>;
