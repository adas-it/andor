using System.Reflection;
using Andor.Foundation.Application;
using Andor.Foundation.Infrastructure;
using Andor.Subscriptions.Domain.Plans;
using Andor.Subscriptions.Domain.Subscriptions;
using Andor.Subscriptions.Infrastructure.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Andor.Subscriptions.Infrastructure.Context;

public class SubscriptionsContextFactory : IDesignTimeDbContextFactory<SubscriptionsContext>
{
    public SubscriptionsContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<SubscriptionsContext>();
        optionsBuilder.UseSqlServer("Server=.;Database=andor_subscriptions;Trusted_Connection=True;");
        return new SubscriptionsContext(optionsBuilder.Options);
    }
}

public class SubscriptionsContext(DbContextOptions<SubscriptionsContext> options, IMessageSenderInterface? messageSender = null)
    : PrincipalContext(options, messageSender)
{
    public const string Schema = "Subscriptions";

    protected override string OutboxSchema => "SubscriptionsOutbox";

    public DbSet<PlanCatalog> PlanCatalogs => Set<PlanCatalog>();

    public DbSet<PlanChangeLogEntry> PlanChangeLog => Set<PlanChangeLogEntry>();

    public DbSet<Subscription> Subscriptions => Set<Subscription>();

    public DbSet<BillingCustomer> BillingCustomers => Set<BillingCustomer>();

    public DbSet<ProcessedProviderEvent> ProcessedProviderEvents => Set<ProcessedProviderEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        _ = modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
    }
}
