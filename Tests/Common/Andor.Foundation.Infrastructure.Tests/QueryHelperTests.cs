using System.Linq.Expressions;
using Andor.Foundation.Application.Queries;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;
using Foundation.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Andor.Foundation.Infrastructure.Tests;

public class QueryHelperTests
{
    private readonly record struct ItemId : IId<ItemId>
    {
        public Guid Value { get; init; }
        public static ItemId Empty => new() { Value = Guid.Empty };
        public static ItemId New() => new() { Value = Guid.NewGuid() };
        public static ItemId Load(Guid value) => new() { Value = value };
    }

    private sealed class Item : Entity<ItemId>
    {
        public string Owner { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public int Amount { get; set; }
    }

    private sealed record ItemSummary(string Title, int Amount);

    private sealed class ItemContext(DbContextOptions<ItemContext> options) : DbContext(options)
    {
        public DbSet<Item> Items => Set<Item>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Item>(entity =>
            {
                entity.HasKey(x => x.Id);
                entity.Property(x => x.Id).HasConversion(id => id.Value, value => ItemId.Load(value));
            });
    }

    private sealed class ItemQueries(DbContext context, Expression<Func<Item, bool>>? userFilter) : QueryHelper<Item, ItemId>(context)
    {
        private readonly Expression<Func<Item, bool>>? _userFilter = userFilter;

        public IQueryable<Item> Many(List<Expression<Func<Item, bool>>> where)
        {
            loggedUserFilter = _userFilter;
            return GetMany(where);
        }

        public IQueryable<Item> Page(Expression<Func<Item, bool>> where, string? orderBy, SearchOrder order, int page, int perPage, out int total)
        {
            loggedUserFilter = _userFilter;
            return GetManyPaginated(where, orderBy, order, page, perPage, out total);
        }

        public IQueryable<Item> PageMany(List<Expression<Func<Item, bool>>>? where, string? orderBy, SearchOrder order, int page, int perPage, out int total)
        {
            loggedUserFilter = _userFilter;
            return GetManyPaginated(where, orderBy, order, page, perPage, out total);
        }
    }

    private static async Task<ItemContext> SeedAsync()
    {
        var context = new ItemContext(new DbContextOptionsBuilder<ItemContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

        context.Items.AddRange(
            new Item { Owner = "ana", Title = "Rent", Amount = 900 },
            new Item { Owner = "ana", Title = "Food", Amount = 300 },
            new Item { Owner = "ana", Title = "Gym", Amount = 50 },
            new Item { Owner = "bob", Title = "Books", Amount = 80 },
            new Item { Owner = "bob", Title = "Food", Amount = 120 });
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return context;
    }

    [Fact]
    public async Task GetByIdAsync_ShouldReturnTheEntityOrNull()
    {
        await using var context = await SeedAsync();
        var existing = context.Items.First();
        var queries = new ItemQueries(context, null);

        (await queries.GetByIdAsync(existing.Id, TestContext.Current.CancellationToken)).Should().NotBeNull();
        (await queries.GetByIdAsync(ItemId.New(), TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task GetMany_WithLoggedUserFilterAndWhere_ShouldApplyBoth()
    {
        await using var context = await SeedAsync();
        var queries = new ItemQueries(context, x => x.Owner == "ana");

        var result = queries.Many([x => x.Amount > 100]).Select(x => x.Title).ToList();

        result.Should().BeEquivalentTo("Rent", "Food");
    }

    [Fact]
    public async Task GetManyPaginated_WithoutLoggedUserFilter_ShouldReturnTotalOfAllMatchesAndOnePage()
    {
        await using var context = await SeedAsync();
        var queries = new ItemQueries(context, null);

        var page = queries.Page(x => x.Amount >= 50, "amount", SearchOrder.Asc, 1, 2, out var total).ToList();

        total.Should().Be(5);
        page.Select(x => x.Amount).Should().Equal(120, 300);
    }

    [Fact]
    public async Task GetManyPaginated_WithLoggedUserFilter_ShouldOnlySeeTheUsersRows()
    {
        await using var context = await SeedAsync();
        var queries = new ItemQueries(context, x => x.Owner == "bob");

        var page = queries.Page(x => x.Amount > 0, "Title", SearchOrder.Desc, 0, 10, out var total).ToList();

        total.Should().Be(2);
        page.Select(x => x.Title).Should().Equal("Food", "Books");
    }

    [Fact]
    public async Task GetManyPaginated_WithUnknownOrderField_ShouldKeepAllRowsUnordered()
    {
        await using var context = await SeedAsync();
        var queries = new ItemQueries(context, null);

        var page = queries.PageMany(null, "doesNotExist", SearchOrder.Asc, 0, 3, out var total).ToList();

        total.Should().Be(5);
        page.Should().HaveCount(3);
    }

    [Fact]
    public async Task GetManyPaginated_PageBeyondTheEnd_ShouldReturnNoRowsButKeepTotal()
    {
        await using var context = await SeedAsync();
        var queries = new ItemQueries(context, null);

        var page = queries.PageMany([x => x.Owner == "ana"], null, SearchOrder.Undefined, 5, 10, out var total).ToList();

        total.Should().Be(3);
        page.Should().BeEmpty();
    }

    [Fact]
    public async Task GetManyPaginated_Projected_WithoutLoggedUserFilter_ShouldProjectCountAndPage()
    {
        await using var context = await SeedAsync();

        var result = Extension.GetManyPaginated<ItemSummary, DbSet<Item>, Item>(
            context.Items, null, [x => x.Amount >= 80], null, x => new ItemSummary(x.Title, x.Amount), 0, 2, out var total).ToList();

        total.Should().Be(4);
        result.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetManyPaginated_Projected_WithLoggedUserFilter_ShouldRestrictBeforeProjecting()
    {
        await using var context = await SeedAsync();

        var result = Extension.GetManyPaginated<ItemSummary, DbSet<Item>, Item>(
            context.Items, x => x.Owner == "bob", null, null, x => new ItemSummary(x.Title, x.Amount), null, null, out var total).ToList();

        total.Should().Be(2);
        result.Select(x => x.Title).Should().BeEquivalentTo("Books", "Food");
    }
}
