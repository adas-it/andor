using System.Text.Json;
using Andor.Foundation.Domain;
using Andor.Foundation.Domain.Events;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;

namespace Andor.Foundation.Infrastructure.Tests;

public class PrincipalContextTests
{
    private readonly record struct DocId : IId<DocId>
    {
        public Guid Value { get; init; }
        public static DocId Empty => new() { Value = Guid.Empty };
        public static DocId New() => new() { Value = Guid.NewGuid() };
        public static DocId Load(Guid value) => new() { Value = value };
    }

    private sealed record Booked : DomainEvent
    {
        public string Title { get; init; } = string.Empty;
    }

    private sealed record Routed : DomainEvent, IQueueRoutedDomainEvent
    {
        public string QueueName => "notifications";
    }

    private sealed class Doc : AggregateRoot<DocId>, ISoftDeletableEntity
    {
        public string Title { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public bool IsDeleted { get; set; }
        public List<Page> Pages { get; set; } = [];

        public void Book(string title) => RaiseDomainEvent(new Booked { Title = title });
        public void Route() => RaiseDomainEvent(new Routed());
    }

    private sealed class Page
    {
        public int Id { get; set; }
        public DocId DocId { get; set; }
    }

    private sealed class DocContext(DbContextOptions options) : PrincipalContext(options)
    {
        public DbSet<Doc> Docs => Set<Doc>();

        protected override string OutboxSchema => "Test";

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Doc>(entity =>
            {
                entity.HasKey(x => x.Id);
                entity.Property(x => x.Id).HasConversion(id => id.Value, value => DocId.Load(value));
                entity.HasMany(x => x.Pages).WithOne().HasForeignKey(p => p.DocId);
            });
            modelBuilder.Entity<Page>(entity =>
            {
                entity.Property(p => p.DocId).HasConversion(id => id.Value, value => DocId.Load(value));
            });

            base.OnModelCreating(modelBuilder);
        }
    }

    private static DbContextOptions Options(string database)
        => new DbContextOptionsBuilder<DocContext>().UseInMemoryDatabase(database).Options;

    [Fact]
    public async Task SoftDeletedRows_AreHiddenUnlessTheFilterIsIgnored()
    {
        var database = Guid.NewGuid().ToString();
        await using (var seed = new DocContext(Options(database)))
        {
            seed.Docs.AddRange(new Doc { Title = "kept" }, new Doc { Title = "gone", IsDeleted = true });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var context = new DocContext(Options(database));

        (await context.Docs.Select(d => d.Title).ToListAsync(TestContext.Current.CancellationToken)).Should().Equal("kept");
        (await context.Docs.IgnoreQueryFilters().CountAsync(TestContext.Current.CancellationToken)).Should().Be(2);
    }

    [Fact]
    public async Task DateTimes_AreReadBackAsUtc()
    {
        var database = Guid.NewGuid().ToString();
        var local = new DateTime(2024, 3, 4, 5, 6, 7, DateTimeKind.Unspecified);
        await using (var seed = new DocContext(Options(database)))
        {
            seed.Docs.Add(new Doc { Title = "dates", CreatedAt = local, ReviewedAt = local });
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var context = new DocContext(Options(database));
        var doc = await context.Docs.SingleAsync(TestContext.Current.CancellationToken);

        doc.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
        doc.CreatedAt.Should().Be(new DateTime(2024, 3, 4, 5, 6, 7, DateTimeKind.Utc));
    }

    [Fact]
    public void RelationshipsThatCascadeAreMadeRestrictive()
    {
        using var context = new DocContext(Options(Guid.NewGuid().ToString()));

        var pageType = context.Model.FindEntityType(typeof(Page));

        Assert.NotNull(pageType);
        var foreignKey = pageType.GetForeignKeys().Single();

        foreignKey.DeleteBehavior.Should().Be(DeleteBehavior.Restrict);
    }

    [Fact]
    public async Task SaveChangesAsync_StoresRaisedEventsAsOutboxMessagesAndClearsThem()
    {
        var database = Guid.NewGuid().ToString();
        var doc = new Doc { Title = "book" };
        doc.Book("Quarterly");
        doc.Route();
        await using (var context = new DocContext(Options(database)))
        {
            context.Docs.Add(doc);
            await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = new DocContext(Options(database));
        var messages = await read.OutboxMessages.OrderBy(m => m.Type).ToListAsync(TestContext.Current.CancellationToken);

        doc.Events.Should().BeEmpty();
        messages.Should().HaveCount(2);
        var booked = messages.Single(m => m.Type == typeof(Booked).AssemblyQualifiedName);
        var payload = JsonSerializer.Deserialize<Booked>(booked.Content);
        Assert.NotNull(payload);
        payload.Title.Should().Be("Quarterly");
        booked.TargetQueue.Should().BeNull();
        booked.ProcessedOn.Should().BeNull();
        messages.Single(m => m.Type == typeof(Routed).AssemblyQualifiedName).TargetQueue.Should().Be("notifications");
    }

    [Fact]
    public async Task SaveChanges_Synchronous_AlsoStoresTheEvents()
    {
        var database = Guid.NewGuid().ToString();
        var doc = new Doc { Title = "sync" };
        doc.Book("Sync");
        using (var context = new DocContext(Options(database)))
        {
            context.Docs.Add(doc);
            context.SaveChanges();
        }

        await using var read = new DocContext(Options(database));
        (await read.OutboxMessages.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        doc.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveChangesAsync_WithoutRaisedEvents_WritesNoOutboxMessages()
    {
        await using var context = new DocContext(Options(Guid.NewGuid().ToString()));
        context.Docs.Add(new Doc { Title = "quiet" });

        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await context.OutboxMessages.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task Upsert_AddsNewEntitiesAndUpdatesKnownOnes()
    {
        var database = Guid.NewGuid().ToString();
        var doc = new Doc { Title = "v1" };
        await using (var first = new DocContext(Options(database)))
        {
            first.Upsert<Doc, DocId>(doc);
            await first.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var second = new DocContext(Options(database)))
        {
            doc.Title = "v2";
            second.Upsert<Doc, DocId>(doc);
            await second.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = new DocContext(Options(database));
        var stored = await read.Docs.SingleAsync(TestContext.Current.CancellationToken);
        stored.Title.Should().Be("v2");
    }

    [Fact]
    public void DbContextOptionsFactory_BuildsInMemoryOptions()
    {
        using var context = new DocContext(DbContextOptionsFactory.Create<DocContext>([]));

        context.Database.ProviderName.Should().Be("Microsoft.EntityFrameworkCore.InMemory");
    }
}
