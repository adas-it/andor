using Andor.Communications.Domain.PushDevices;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Domain.ValueObjects;
using Andor.Communications.Infrastructure.Context;
using Andor.Foundation.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Andor.Communications.Infrastructure;

public class CommandsPushDeviceRepository(CommunicationContext context) : ICommandsPushDeviceRepository
{
    public async Task<IReadOnlyList<PushDevice>> GetByRecipientAsync(RecipientId recipientId, CancellationToken cancellationToken)
        => await context.PushDevice
            .Where(x => x.RecipientId == recipientId)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);

    public Task<PushDevice?> GetByEndpointAsync(string endpoint, CancellationToken cancellationToken)
    {
        var hash = PushDevice.HashOf(endpoint);
        return context.PushDevice.FirstOrDefaultAsync(x => x.EndpointHash == hash, cancellationToken);
    }

    public async Task PersistAsync(PushDevice device, CancellationToken cancellationToken)
    {
        context.Upsert<PushDevice, PushDeviceId>(device);
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(PushDevice device, CancellationToken cancellationToken)
    {
        context.PushDevice.Remove(device);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another delivery, or the person, removed it first.
            context.Entry(device).State = EntityState.Detached;
        }
    }
}
