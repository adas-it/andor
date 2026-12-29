using Andor.Tasks.Application;
using Microsoft.EntityFrameworkCore;

namespace Andor.Tasks.Infrastructure;

public sealed class TasksDataEraser(TasksContext context) : ITasksDataEraser
{
    public async Task EraseAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var tasks = await context.Tasks
            .Where(x => x.AccountId == accountId)
            .ToListAsync(cancellationToken);

        context.Tasks.RemoveRange(tasks);
        _ = await context.SaveChangesAsync(cancellationToken);
    }
}
