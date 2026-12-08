using Andor.Foundation.Domain.ValuesObjects;
using Andor.Users.Domain.Users.ValueObjects;

namespace Andor.Users.Application.Commands;

public record CreateUserCommand(
    UserId Id,
    Email Email,
    string FirstName,
    string LastName,
    Guid PreferredCurrencyId,
    Guid PreferredLanguageId,
    bool MarketingOptIn,
    bool TermsAndConditionsAccepted,
    bool PrivacyPolicyAccepted,
    // Not persisted on User (that's Identity's own concern) — carried only so CreateUserAsync
    // can hand it off on the "request-identity-user" queue after the User is provisioned. It is the
    // hash of the one-time password setup ticket, never a password.
    string? PasswordSetupTicketHash,
    DateTime? PasswordSetupTicketExpiresAt,
    CancellationToken CancellationToken,
    // Sign-up from an invite link (Epic #278): passed through to Accounts' provisioning, not persisted on User.
    Guid? InviteId = null,
    bool SkipPersonalAccount = false,
    string? Country = null);
