using System.Text.Json;
using Andor.Foundation.Infrastructure.Outbox;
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
            .ThenByDescending(g => g.IsFavorite)
            .ThenByDescending(g => g.Priority)
            .ThenBy(g => g.Deadline)
            .ThenBy(g => g.Name)
            .ToListAsync(ct);
    }

    public Task<Goal?> GetByIdAsync(Guid accountId, Guid goalId, CancellationToken ct)
        => context.Goals
            .AsSplitQuery()
            .Include(g => g.FundingAssets)
            .Include(g => g.NotesList)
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

    public Task AddNoteAsync(GoalNote note, CancellationToken ct)
        => context.GoalNotes.AddAsync(note, ct).AsTask();

    public Task<GoalNote?> GetNoteAsync(Guid accountId, Guid goalId, Guid noteId, CancellationToken ct)
        => context.GoalNotes.FirstOrDefaultAsync(n => n.AccountId == accountId && n.GoalId == goalId && n.Id == noteId, ct);

    public Task DeleteNoteAsync(GoalNote note, CancellationToken ct)
    {
        context.GoalNotes.Remove(note);
        return Task.CompletedTask;
    }

    public async Task EnqueueGoalDeletedEventAsync(Guid accountId, Guid goalId, Guid userId, DateTime utcNow, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new
        {
            AccountId = accountId,
            GoalId = goalId,
            UserId = userId,
            OccurredOn = utcNow
        });

        await context.OutboxMessages.AddAsync(new OutboxMessage
        {
            Type = "GoalDeletedEvent",
            Content = payload,
            OccurredOn = new DateTimeOffset(utcNow, TimeSpan.Zero)
        }, ct);
    }

    public Task SaveChangesAsync(CancellationToken ct)
        => context.SaveChangesAsync(ct);

    public void Remove(Goal goal)
        => context.Goals.Remove(goal);
}
