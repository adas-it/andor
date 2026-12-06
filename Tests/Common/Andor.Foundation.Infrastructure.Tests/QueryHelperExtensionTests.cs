using Andor.Foundation.Application.Queries;
using Foundation.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Andor.Foundation.Infrastructure.Tests;

public class QueryHelperExtensionTests
{
    private sealed class Parent
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Rank { get; set; }
        public Child? Child { get; set; }
    }

    private sealed class Child
    {
        public int Id { get; set; }
        public int ParentId { get; set; }
        public string Note { get; set; } = string.Empty;
    }

    private sealed record ParentSummary(string Name, int Rank);

    private sealed class ParentContext(DbContextOptions<ParentContext> options) : DbContext(options)
    {
        public DbSet<Parent> Parents => Set<Parent>();
    }

    private static async Task<ParentContext> SeedAsync()
    {
        var context = new ParentContext(new DbContextOptionsBuilder<ParentContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        context.Parents.AddRange(
            new Parent { Id = 1, Name = "carol", Rank = 3, Child = new Child { Id = 1, Note = "first" } },
            new Parent { Id = 2, Name = "alice", Rank = 1, Child = new Child { Id = 2, Note = "second" } },
            new Parent { Id = 3, Name = "bob", Rank = 2, Child = new Child { Id = 3, Note = "third" } });
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        return context;
    }

    [Theory]
    [InlineData(SearchOrder.Asc, "alice,bob,carol")]
    [InlineData(SearchOrder.Desc, "carol,bob,alice")]
    public async Task GetManyPaginated_WithoutInclude_OrdersByTheNamedPropertyIgnoringCase(SearchOrder order, string expected)
    {
        await using var context = await SeedAsync();

        var page = Extension.GetManyPaginated<DbSet<Parent>, Parent>(context.Parents, null, null, "NAME", order, 0, 10, out var total);

        total.Should().Be(3);
        string.Join(',', page.Select(p => p.Name)).Should().Be(expected);
    }

    [Fact]
    public async Task GetManyPaginated_WithoutInclude_AppliesTheFiltersAndPaging()
    {
        await using var context = await SeedAsync();

        var page = Extension.GetManyPaginated<DbSet<Parent>, Parent>(
            context.Parents, p => p.Rank > 1, [p => p.Name != "bob"], "rank", SearchOrder.Asc, 0, 5, out var total);

        total.Should().Be(1);
        page.Select(p => p.Name).Should().Equal("carol");
    }

    [Fact]
    public async Task GetManyPaginated_WithInclude_LoadsTheRelatedEntity()
    {
        await using var context = await SeedAsync();

        var page = Extension.GetManyPaginated<DbSet<Parent>, Parent>(
            context.Parents, null, null, "rank", SearchOrder.Asc, 0, 2, p => p.Child!, out var total);

        total.Should().Be(3);
        page.ToList().Select(p => p.Child?.Note).Should().Equal("second", "third");
    }

    [Fact]
    public async Task GetManyPaginated_Projected_WithPagingOmitted_ReturnsEverything()
    {
        await using var context = await SeedAsync();

        var all = Extension.GetManyPaginated<ParentSummary, DbSet<Parent>, Parent>(
            context.Parents, null, null, null, p => new ParentSummary(p.Name, p.Rank), null, null, out var total).ToList();

        total.Should().Be(3);
        all.Should().HaveCount(3);
    }

    [Fact]
    public async Task GetManyPaginated_Projected_WithAnOrderKeyThatIsNotAProperty_IgnoresIt()
    {
        await using var context = await SeedAsync();

        var all = Extension.GetManyPaginated<ParentSummary, DbSet<Parent>, Parent>(
            context.Parents, null, null, new Dictionary<string, SearchOrder> { ["Missing"] = SearchOrder.Desc },
            p => new ParentSummary(p.Name, p.Rank), 0, 10, out var total).ToList();

        total.Should().Be(3);
        all.Select(p => p.Name).Should().BeEquivalentTo("carol", "alice", "bob");
    }
}
