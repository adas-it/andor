using Andor.Accounts.Application.History;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public sealed class HistoryStore(AccountsContext context) : IHistoryStore, INoticeAudienceQuery
{
    public async Task<bool> AddAsync(FinancialMovementEvent row, CancellationToken cancellationToken)
    {
        if (await context.Set<FinancialMovementEvent>().AnyAsync(x => x.Id == row.Id, cancellationToken))
        {
            return false;
        }

        _ = context.Set<FinancialMovementEvent>().Add(row);
        _ = await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> AddAsync(AccountEvent row, CancellationToken cancellationToken)
    {
        if (await context.Set<AccountEvent>().AnyAsync(x => x.Id == row.Id, cancellationToken))
        {
            return false;
        }

        _ = context.Set<AccountEvent>().Add(row);
        _ = await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<NoticeAudience?> AudienceAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var id = AccountId.Load(accountId);
        var account = await context.Set<Account>().AsNoTracking().IgnoreAutoIncludes()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (account is null)
        {
            return null;
        }

        var members = await context.Set<AccountUser>().AsNoTracking().IgnoreAutoIncludes()
            .Where(x => x.AccountId == id)
            .Select(x => x.UserId)
            .ToListAsync(cancellationToken);

        return new NoticeAudience(account.Name?.Value ?? string.Empty, members);
    }
}
