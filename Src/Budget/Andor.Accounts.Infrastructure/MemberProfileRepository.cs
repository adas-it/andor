using Andor.Accounts.Domain.Members;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public class MemberProfileRepository(AccountsContext context) : IMemberProfileRepository
{
    public async Task<IReadOnlyDictionary<Guid, MemberProfile>> GetManyAsync(IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<Guid, MemberProfile>();
        }

        return await context.Set<MemberProfile>().AsNoTracking()
            .Where(x => userIds.Contains(x.UserId))
            .ToDictionaryAsync(x => x.UserId, cancellationToken);
    }

    public async Task UpsertAsync(Guid userId, string? firstName, string? lastName, CancellationToken cancellationToken)
    {
        var existing = await context.Set<MemberProfile>().FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
        if (existing is null)
        {
            _ = context.Set<MemberProfile>().Add(MemberProfile.From(userId, firstName, lastName));
        }
        else
        {
            existing.Rename(firstName, lastName);
        }

        _ = await context.SaveChangesAsync(cancellationToken);
    }
}
