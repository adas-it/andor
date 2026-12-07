using System.Text.Json;
using Andor.Foundation.Domain;
using Andor.Foundation.Domain.Events;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Foundation.Infrastructure;

public static class DbContextOptionsFactory
{
    public static DbContextOptions<TContext> Create<TContext>(string[] args)
        where TContext : DbContext
    {
        var optionsBuilder = new DbContextOptionsBuilder<TContext>();

        _ = optionsBuilder.UseInMemoryDatabase("inmemory");

        return optionsBuilder.Options;
    }
}

public abstract class PrincipalContext(DbContextOptions options)
    : DbContext(options)
{
    private readonly DbContextOptions _options = options;

    /// <summary>
    /// Schema that owns this module's Outbox table. Each module must supply its own, since
    /// modules can share the same physical database.
    /// </summary>
    protected abstract string OutboxSchema { get; }

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        _ = modelBuilder.Ignore<Name>();
        _ = modelBuilder.Ignore<Description>();
        _ = modelBuilder.Ignore<Value>();
        _ = modelBuilder.Ignore<Andor.Foundation.Domain.Events.DomainEvent>();

        _ = modelBuilder.ApplyConfiguration(new OutboxMessageConfig(OutboxSchema));

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            entityType.GetForeignKeys()
                .Where(fk => !fk.IsOwnership && fk.DeleteBehavior == DeleteBehavior.Cascade)
                .ToList()
                .ForEach(fk => fk.DeleteBehavior = DeleteBehavior.Restrict);
        }

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(ISoftDeletableEntity).IsAssignableFrom(entityType.ClrType))
            {
                _ = modelBuilder.Entity(entityType.ClrType)
                    .Property<bool>(nameof(ISoftDeletableEntity.IsDeleted))
                    .HasDefaultValue(false);

                entityType.AddSoftDeleteQueryFilter();
            }

            foreach (var property in entityType.GetProperties()
                         .Where(p => p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?)))
            {
                var converter = new ValueConverter<DateTime, DateTime>(
                    v => v.Kind == DateTimeKind.Utc ? v : DateTime.SpecifyKind(v, DateTimeKind.Utc),
                    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

                property.SetValueConverter(converter);
            }
        }
    }

    public void Upsert<T, TEntityId>(T entity)
        where T : Entity<TEntityId>
        where TEntityId : IEquatable<TEntityId>, IId<TEntityId>
    {
        if (Set<T>().Any(x => x.Id.Equals(entity.Id)))
        {
            _ = Set<T>().Update(entity);
        }
        else
        {
            _ = Set<T>().Add(entity);
        }
    }

    public override int SaveChanges()
    {
        EnqueueDomainEventsToOutbox();
        var publishes = AddsOutboxMessages();

        var saved = base.SaveChanges();
        if (publishes)
        {
            WakeOutboxDispatcher();
        }

        return saved;
    }

    public async override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnqueueDomainEventsToOutbox();
        var publishes = AddsOutboxMessages();

        var saved = await base.SaveChangesAsync(cancellationToken);
        if (publishes)
        {
            WakeOutboxDispatcher();
        }

        return saved;
    }

    /// <summary>The rows of the domain events and the ones a module adds by itself.</summary>
    private bool AddsOutboxMessages() => ChangeTracker.Entries<OutboxMessage>().Any(x => x.State == EntityState.Added);

    /// <summary>
    /// Contexts registered in DI reach the signal of the application; the ones the dispatcher builds by hand, and hosts
    /// without a dispatcher, have none.
    /// </summary>
    private void WakeOutboxDispatcher()
        => _options.FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider?.GetService<OutboxSignal>()?.Notify();

    /// <summary>
    /// Collects the domain events raised by tracked aggregates and persists them as
    /// <see cref="OutboxMessage"/> entries within the SAME change tracker, so they are
    /// committed atomically together with the aggregate changes (transactional Outbox).
    /// </summary>
    private void EnqueueDomainEventsToOutbox()
    {
        var domainEntities = this.ChangeTracker
            .Entries<IAggregateRoot>()
            .Where(x => x.Entity.Events != null && x.Entity.Events.Any())
            .ToList();

        if (domainEntities.Count == 0)
        {
            return;
        }

        var outboxMessages = domainEntities
            .SelectMany(x => x.Entity.Events)
            .Select(domainEvent =>
            {
                var eventType = domainEvent.GetType();

                return new OutboxMessage
                {
                    Id = Guid.NewGuid(),
                    OccurredOn = DateTimeOffset.UtcNow,
                    Type = eventType.AssemblyQualifiedName!,
                    Content = JsonSerializer.Serialize(domainEvent, eventType),
                    TargetQueue = (domainEvent as IQueueRoutedDomainEvent)?.QueueName,
                };
            })
            .ToList();

        domainEntities.ForEach(entity => entity.Entity.ClearEvents());

        Set<OutboxMessage>().AddRange(outboxMessages);
    }
}
