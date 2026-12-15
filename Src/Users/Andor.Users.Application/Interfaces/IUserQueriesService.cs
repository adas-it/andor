using Andor.Foundation.Contracts.Results;
using Andor.Users.Contracts.Responses;

namespace Andor.Users.Application.Interfaces;

public interface IUserQueriesService
{
    Task<ApplicationResult<UserPreferencesOutput?>> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<ApplicationResult<UserPublicData?>> GetPublicDataByIdAsync(Guid id,
        CancellationToken cancellationToken);
}
