using Andor.Communications.Domain.PushDevices;
using Andor.Communications.Domain.Users.ValueObjects;

namespace Andor.Communications.Domain.Repositories;

public interface ICommandsPushDeviceRepository
{
    /// <summary>The devices of a person, newest first.</summary>
    Task<IReadOnlyList<PushDevice>> GetByRecipientAsync(RecipientId recipientId, CancellationToken cancellationToken);

    Task<PushDevice?> GetByEndpointAsync(string endpoint, CancellationToken cancellationToken);

    Task PersistAsync(PushDevice device, CancellationToken cancellationToken);

    /// <summary>Safe to repeat: a device that is already gone is ignored.</summary>
    Task RemoveAsync(PushDevice device, CancellationToken cancellationToken);
}
