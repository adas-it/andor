using Andor.Accounts.Application;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure;

public sealed class SharedBudgets(AccountsContext context) : ISharedBudgets
{
    public Task<bool> PaysForOthersAsync(Guid userId, CancellationToken cancellationToken)
        => context.Set<Account>().AsNoTracking()
            .AnyAsync(a => a.BillingOwnerUserId == userId && !a.IsDeleted && a.Members.Any(m => m.UserId != userId),
                cancellationToken);
}
