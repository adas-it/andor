using Andor.Tasks.Domain;
using Andor.Tasks.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Andor.Tasks.ComponentTests;

public sealed class Phase0FixesTests
{
    private static readonly CancellationToken Token = CancellationToken.None;

    [Fact]
    public async Task B11_TasksDataEraser_DeletesAccountTasks_AndIsIdempotent()
    {
        var options = new DbContextOptionsBuilder<TasksContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var ctx = new TasksContext(options);

        var accountId = Guid.NewGuid();
        var otherAccountId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        ctx.Tasks.AddRange(
            PlanningTask.Create(accountId, new PlanningTaskDetails("T1", null, null, null, null, null, null, null), now).Task!,
            PlanningTask.Create(otherAccountId, new PlanningTaskDetails("T2", null, null, null, null, null, null, null), now).Task!);
        await ctx.SaveChangesAsync(Token);

        var eraser = new TasksDataEraser(ctx);
        await eraser.EraseAsync(accountId, Token);
        await eraser.EraseAsync(accountId, Token);

        (await ctx.Tasks.Where(x => x.AccountId == accountId).CountAsync(Token)).Should().Be(0);
        (await ctx.Tasks.Where(x => x.AccountId == otherAccountId).CountAsync(Token)).Should().Be(1);
    }
}
