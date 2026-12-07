using Andor.Accounts.Application.Invites;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Invites;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public sealed class InviteReadRepository(AccountsContext context) : IInviteReadRepository
{
    public async Task<IReadOnlyList<PendingInvite>> PendingForAsync(Guid userId, string? email, DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var user = UserId.Load(userId);
        // Pending = active, not accepted and not expired (an expired invite cannot be accepted any more).
        var query = context.Set<Invite>().AsNoTracking().Where(x => x.IsActive && !x.IsAccepted && x.ExpiresAt > utcNow);

        var mail = TryEmail(email);
        query = mail is null
            ? query.Where(x => x.UserId == user)
            : query.Where(x => x.UserId == user || (x.UserId == null && x.Email == mail));

        var invites = await query.ToListAsync(cancellationToken);
        if (invites.Count == 0)
        {
            return [];
        }

        var accountIds = invites.Select(x => x.AccountId).Distinct().ToList();

        // An invite to an account the caller already belongs to cannot be accepted: not shown.
        var memberOf = (await context.Set<AccountUser>().AsNoTracking()
                .Where(x => x.UserId == userId && accountIds.Contains(x.AccountId))
                .Select(x => x.AccountId)
                .ToListAsync(cancellationToken))
            .Select(x => x.Value)
            .ToHashSet();
        invites = invites.Where(x => !memberOf.Contains(x.AccountId.Value)).ToList();
        accountIds = accountIds.Where(x => !memberOf.Contains(x.Value)).ToList();
        if (invites.Count == 0)
        {
            return [];
        }
        var accounts = (await context.Account.AsNoTracking()
                .Where(x => accountIds.Contains(x.Id) && !x.IsDeleted)
                .Select(x => new { x.Id, x.Name })
                .ToListAsync(cancellationToken))
            .ToDictionary(x => x.Id.Value, x => x.Name?.Value ?? string.Empty);

        // Who invited: the "convidou" line of the account history (refId = the invite, or the user for user invites).
        var accountGuids = accounts.Keys.ToList();
        var refIds = invites.Select(x => x.Id.Value).Append(userId).Distinct().ToList();
        var events = await context.Set<AccountEvent>().AsNoTracking()
            .Where(x => accountGuids.Contains(x.AccountId) && x.Kind == AccountEventKinds.Members
                        && x.Action == AccountEventActions.Invited && x.RefId != null && refIds.Contains(x.RefId.Value))
            .Select(x => new { x.AccountId, x.RefId, x.ActorUserId, x.OccurredAt })
            .ToListAsync(cancellationToken);

        var result = new List<PendingInvite>();
        foreach (var invite in invites)
        {
            if (!accounts.TryGetValue(invite.AccountId.Value, out var accountName))
            {
                continue;
            }

            var refId = invite.UserId.HasValue && invite.Email is null ? userId : invite.Id.Value;
            var invited = events
                .Where(x => x.AccountId == invite.AccountId.Value && x.RefId == refId)
                .MaxBy(x => x.OccurredAt);

            result.Add(new PendingInvite(invite.Id.Value, invite.AccountId.Value, accountName, invite.Permission,
                invited?.ActorUserId, invited?.OccurredAt));
        }

        return result;
    }

    private static Email? TryEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        try
        {
            // Invites are stored in lower case (InvitesController).
            return new Email(email.Trim().ToLowerInvariant());
        }
        catch (Exception)
        {
            return null;
        }
    }
}
