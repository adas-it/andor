using Andor.Foundation.Domain.SeedWork.CommandRepository;
using Andor.Onboarding.Domain.ValueObjects;

namespace Andor.Onboarding.Domain.Repositories;

public interface ICommandsSignupRequestRepository : ICommandRepository<SignupRequest, SignupRequestId>
{
    Task<SignupRequest?> GetByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>Whether any sign-up of <paramref name="email"/> was verified (that is, the e-mail already has a user).</summary>
    Task<bool> HasVerifiedAsync(string email, CancellationToken cancellationToken);
}
