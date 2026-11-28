using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Onboarding.Contracts.Responses;

namespace Andor.Onboarding.Application.Interfaces;

public interface ISignupCommandsService
{
    Task<ApplicationResult<object?>> StartSignupAsync(string name, string email, string preferredLanguage,
        ApplicationUser currentUser, CancellationToken cancellationToken);

    Task<ApplicationResult<VerifySignupOutput?>> VerifySignupAsync(string email, string code,
        string preferredLanguage, bool marketingOptIn, bool termsAndConditionsAccepted,
        bool privacyPolicyAccepted, ApplicationUser currentUser, CancellationToken cancellationToken);
}
