using Andor.Goals.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Andor.Goals.ComponentTests;

/// <summary>
/// The component tests use the in-memory store, which never runs migrations. This check needs no database and catches
/// what would otherwise stop the service only when it starts in production.
/// </summary>
public class MigrationsTests
{
    [Fact]
    public void Model_HasNoChangesMissingFromTheMigrations()
    {
        using var context = new GoalsContext(
            new DbContextOptionsBuilder<GoalsContext>().UseSqlServer("Server=unused;Database=unused").Options);

        Assert.False(context.Database.HasPendingModelChanges());
    }
}
