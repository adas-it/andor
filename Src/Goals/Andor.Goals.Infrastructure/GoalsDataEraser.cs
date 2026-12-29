using Andor.Goals.Application;
using Microsoft.EntityFrameworkCore;

namespace Andor.Goals.Infrastructure;

public sealed class GoalsDataEraser(GoalsContext context) : IGoalsDataEraser
{
    public async Task EraseAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var goals = await context.Goals
            .Include(x => x.FundingAssets)
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);

        context.Goals.RemoveRange(goals);
        _ = await context.SaveChangesAsync(cancellationToken);
    }
}
