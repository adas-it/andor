using Andor.Tasks.Application;
using Andor.Tasks.Domain;
using Microsoft.EntityFrameworkCore;

namespace Andor.Tasks.Infrastructure;

public sealed class TaskRepository(TasksContext context) : ITaskRepository
{
    public async Task<IReadOnlyCollection<PlanningTask>> GetByAccountAsync(
        Guid accountId,
        string? status,
        Guid? assetId,
        Guid? goalId,
        CancellationToken ct)
    {
        var query = context.Tasks.Where(t => t.AccountId == accountId);

        if (string.Equals(status, "open", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(t => t.DoneAt == null);
        }
        else if (string.Equals(status, "done", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(t => t.DoneAt != null);
        }

        if (assetId.HasValue)
        {
            query = query.Where(t => t.AssetId == assetId.Value);
        }

        if (goalId.HasValue)
        {
            query = query.Where(t => t.GoalId == goalId.Value);
        }

        return await query
            .OrderBy(t => t.DoneAt.HasValue)
            .ThenBy(t => t.DueDate == null)
            .ThenBy(t => t.DueDate)
            .ThenBy(t => t.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyCollection<PlanningTask>> GetAllByAccountAsync(Guid accountId, CancellationToken ct)
        => await context.Tasks
            .Where(t => t.AccountId == accountId)
            .OrderBy(t => t.DueDate == null)
            .ThenBy(t => t.DueDate)
            .ThenBy(t => t.CreatedAt)
            .ToListAsync(ct);

    public Task<PlanningTask?> GetByIdAsync(Guid accountId, Guid taskId, CancellationToken ct)
        => context.Tasks.FirstOrDefaultAsync(t => t.AccountId == accountId && t.Id == taskId, ct);

    public Task<PlanningTask?> GetByExpectedMovementIdAsync(Guid accountId, Guid movementId, CancellationToken ct)
        => context.Tasks.FirstOrDefaultAsync(t => t.AccountId == accountId && t.ExpectedMovementId == movementId, ct);

    public Task<PlanningTask?> GetNextOccurrenceAsync(Guid accountId, Guid previousTaskId, CancellationToken ct)
        => context.Tasks.FirstOrDefaultAsync(t => t.AccountId == accountId && t.PreviousTaskId == previousTaskId, ct);

    public async Task<IReadOnlyCollection<PlanningTask>> GetDueRemindersAsync(DateTime utcNow, int take, CancellationToken ct)
        => await context.Tasks
            .Where(t => t.RemindAtUtc != null && t.RemindAtUtc <= utcNow && t.DoneAt == null)
            .OrderBy(t => t.RemindAtUtc)
            .Take(take)
            .ToListAsync(ct);

    public async Task<IReadOnlyCollection<PlanningTask>> GetByMemberAsync(Guid accountId, Guid userId, CancellationToken ct)
        => await context.Tasks
            .Where(t => t.AccountId == accountId && (t.ResponsibleUserId == userId || t.ReminderUserId == userId))
            .ToListAsync(ct);

    public Task<int> CountOpenAsync(Guid accountId, CancellationToken ct)
        => context.Tasks.CountAsync(t => t.AccountId == accountId && t.DoneAt == null, ct);

    public Task AddAsync(PlanningTask task, CancellationToken ct)
        => context.Tasks.AddAsync(task, ct).AsTask();

    public Task AddRangeAsync(IEnumerable<PlanningTask> tasks, CancellationToken ct)
        => context.Tasks.AddRangeAsync(tasks, ct);

    public async Task<bool> TrySaveChangesAsync(CancellationToken ct)
    {
        try
        {
            await context.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    public Task SaveChangesAsync(CancellationToken ct)
        => context.SaveChangesAsync(ct);

    public void SetOriginalRowVersion(PlanningTask task, byte[] rowVersion)
        => context.Entry(task).Property(x => x.RowVersion).OriginalValue = rowVersion;

    public void Remove(PlanningTask task)
        => context.Tasks.Remove(task);

    public async Task<decimal> GetReservationBalanceAsync(Guid accountId, PlanSubjectType subjectType, Guid subjectId, CancellationToken ct)
    {
        var sum = await context.Reservations
            .Where(r => r.AccountId == accountId && r.SubjectType == subjectType && r.SubjectId == subjectId)
            .SumAsync(r => (decimal?)r.Amount, ct);
        return Math.Max(0m, decimal.Round(sum ?? 0m, 2, MidpointRounding.AwayFromZero));
    }

    public async Task<Dictionary<(PlanSubjectType SubjectType, Guid SubjectId), decimal>> GetReservationBalancesAsync(Guid accountId, CancellationToken ct)
    {
        var rows = await context.Reservations
            .Where(r => r.AccountId == accountId)
            .GroupBy(r => new { r.SubjectType, r.SubjectId })
            .Select(g => new { g.Key.SubjectType, g.Key.SubjectId, Sum = g.Sum(x => x.Amount) })
            .ToListAsync(ct);

        return rows.ToDictionary(
            x => (x.SubjectType, x.SubjectId),
            x => Math.Max(0m, decimal.Round(x.Sum, 2, MidpointRounding.AwayFromZero)));
    }

    public Task AddReservationAsync(PlanReservation reservation, CancellationToken ct)
        => context.Reservations.AddAsync(reservation, ct).AsTask();

    public async Task RemoveReservationsBySubjectAsync(Guid accountId, PlanSubjectType subjectType, Guid subjectId, CancellationToken ct)
    {
        var items = await context.Reservations
            .Where(r => r.AccountId == accountId && r.SubjectType == subjectType && r.SubjectId == subjectId)
            .ToListAsync(ct);
        if (items.Count > 0)
        {
            context.Reservations.RemoveRange(items);
        }
    }

    public async Task<IReadOnlyCollection<PlanTemplate>> GetTemplatesAsync(Guid accountId, CancellationToken ct)
        => await context.Templates
            .Where(t => t.AccountId == accountId)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

    public Task<PlanTemplate?> GetTemplateByIdAsync(Guid accountId, Guid templateId, CancellationToken ct)
        => context.Templates.FirstOrDefaultAsync(t => t.AccountId == accountId && t.Id == templateId, ct);

    public Task AddTemplateAsync(PlanTemplate template, CancellationToken ct)
        => context.Templates.AddAsync(template, ct).AsTask();

    public void RemoveTemplate(PlanTemplate template)
        => context.Templates.Remove(template);
}
