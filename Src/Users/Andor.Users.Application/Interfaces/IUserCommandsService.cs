using Andor.Users.Application.Commands;
using Andor.Users.Contracts.Requests;
using Andor.Users.Contracts.Responses;
using Andor.Foundation.Contracts.Results;

namespace Andor.Users.Application.Interfaces;

public interface IUserCommandsService
{
    Task<ApplicationResult<UserPreferencesOutput?>> CreateUserAsync(CreateUserCommand command);

    /// <summary>Changes the user's own name and preferred currency/language (null keeps the current one).</summary>
    Task<ApplicationResult<UserPreferencesOutput?>> UpdateUserAsync(Guid userId, UpdateUserInput input,
        CancellationToken cancellationToken);
}
