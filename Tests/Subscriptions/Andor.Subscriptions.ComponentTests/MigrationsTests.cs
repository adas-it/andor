using Andor.Subscriptions.Infrastructure.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Andor.Subscriptions.ComponentTests;

/// <summary>
/// The component tests use the in-memory store, which never runs migrations. These checks need no database and catch
/// what would otherwise stop the service only when it starts in production.
/// </summary>
public class MigrationsTests
{
    private static SubscriptionsContext NewSqlServerContext()
        => new(new DbContextOptionsBuilder<SubscriptionsContext>().UseSqlServer("Server=unused;Database=unused").Options);

    [Fact]
    public void Model_HasNoChangesMissingFromTheMigrations()
    {
        using var context = NewSqlServerContext();

        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void Migrations_OnlyTouchTheSchemasOfTheModel()
    {
        using var context = NewSqlServerContext();

        var script = context.GetService<IMigrator>().GenerateScript();

        Assert.Contains("[Subscriptions].[PlanPrice]", script, StringComparison.Ordinal);
        Assert.DoesNotContain("[Subscription].", script, StringComparison.Ordinal);
    }
}
