using Andor.Communications.Domain.Users;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Foundation.Domain.SeedWork.CommandRepository;

namespace Andor.Communications.Domain.Repositories;

public interface ICommandsRecipientRepository :
    ICommandRepository<Recipient, RecipientId>
{
    /// <summary>The registered recipient with this e-mail, or null (e.g. an address outside the platform).</summary>
    Task<Recipient?> GetByUnsubscribeTokenAsync(string token, CancellationToken cancellationToken);

    Task<Recipient?> GetByEmailAsync(string email, CancellationToken cancellationToken);
}
