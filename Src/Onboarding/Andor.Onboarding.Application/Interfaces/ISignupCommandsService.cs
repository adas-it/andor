using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Onboarding.Contracts.Requests;
using Andor.Onboarding.Contracts.Responses;

namespace Andor.Onboarding.Application.Interfaces;

public interface ISignupCommandsService
{
    Task<ApplicationResult<object?>> StartSignupAsync(string name, string email, string preferredLanguage,
        ApplicationUser currentUser, CancellationToken cancellationToken);

    Task<ApplicationResult<VerifySignupOutput?>> VerifySignupAsync(string email, string code,
        string preferredLanguage, bool marketingOptIn, bool termsAndConditionsAccepted,
        bool privacyPolicyAccepted, ApplicationUser currentUser, CancellationToken cancellationToken, string? country = null);

    /// <summary>
    /// Sign-up from an invite link (Epic #278): checks the token with Accounts, takes the invited e-mail and answers the
    /// same one-time password ticket as verify. The new user joins the invite's account and gets no personal account.
    /// </summary>
    Task<ApplicationResult<VerifySignupOutput?>> SignupFromInviteAsync(InviteSignupInput input, ApplicationUser currentUser,
        CancellationToken cancellationToken);
}
