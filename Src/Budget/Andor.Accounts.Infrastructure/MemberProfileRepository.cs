using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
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

    public async Task SetEmailAsync(Guid userId, string email, CancellationToken cancellationToken)
    {
        var profile = await context.Set<MemberProfile>().FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
        if (profile is null)
        {
            profile = MemberProfile.From(userId, null, null);
            _ = context.Set<MemberProfile>().Add(profile);
        }

        if (!string.Equals(profile.Email, email.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            profile.SetEmail(email);
            _ = await context.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<bool> IsMemberEmailAsync(Guid accountId, string email, CancellationToken cancellationToken)
    {
        var value = email.Trim().ToLowerInvariant();
        var id = AccountId.Load(accountId);
        var ids = await context.Set<Account>().AsNoTracking()
            .Where(a => a.Id == id)
            .SelectMany(a => a.Members.Select(m => m.UserId))
            .ToListAsync(cancellationToken);
        return await context.Set<MemberProfile>().AsNoTracking()
            .AnyAsync(p => ids.Contains(p.UserId) && p.Email == value, cancellationToken);
    }
}
