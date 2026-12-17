using Andor.Goals.Application;
using Andor.Goals.Domain;
using Microsoft.EntityFrameworkCore;

namespace Andor.Goals.Infrastructure;

public sealed class GoalRepository(GoalsContext context) : IGoalRepository
{
    public async Task<IReadOnlyCollection<Goal>> GetByAccountAsync(Guid accountId, bool includeCompleted, CancellationToken ct)
    {
        var query = context.Goals
            .Include(g => g.FundingAssets)
            .Where(g => g.AccountId == accountId);

        if (!includeCompleted)
        {
            query = query.Where(g => g.CompletedAt == null);
        }

        return await query
            .OrderBy(g => g.CompletedAt.HasValue)
            .ThenBy(g => g.Deadline)
            .ThenBy(g => g.Name)
            .ToListAsync(ct);
    }

    public Task<Goal?> GetByIdAsync(Guid accountId, Guid goalId, CancellationToken ct)
        => context.Goals
            .Include(g => g.FundingAssets)
            .FirstOrDefaultAsync(g => g.AccountId == accountId && g.Id == goalId, ct);

    public async Task<IReadOnlyCollection<Goal>> GetByIdsAsync(Guid accountId, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        return await context.Goals
            .AsNoTracking()
            .Where(g => g.AccountId == accountId && ids.Contains(g.Id))
            .ToListAsync(ct);
    }

    public Task<int> CountActiveAsync(Guid accountId, CancellationToken ct)
        => context.Goals.CountAsync(g => g.AccountId == accountId && g.CompletedAt == null, ct);

    public Task AddAsync(Goal goal, CancellationToken ct)
        => context.Goals.AddAsync(goal, ct).AsTask();

    public Task SaveChangesAsync(CancellationToken ct)
        => context.SaveChangesAsync(ct);

    public void Remove(Goal goal)
        => context.Goals.Remove(goal);
}
