using Andor.Assets.Domain.Investments.Movements;
using Andor.Assets.Domain.Investments.Movements.ValueObjects;
using Andor.Assets.Domain.Investments.Tickers;
using Andor.Assets.Domain.Investments.Tickers.ValueObjects;
using Andor.Assets.Infrastructure;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Assets.ComponentTests;

/// <summary>The soft-delete query filter and the IsDeleted index configured by <see cref="InvestmentContext"/>.</summary>
public sealed class InvestmentContextSoftDeleteTests
{
    /// <summary>
    /// The production model leaves <see cref="Movement"/> unmapped (no configuration, no id conversion), which EF rejects
    /// when the model is built; this subclass only completes that mapping so the soft-delete setup can be exercised.
    /// </summary>
    private sealed class TestInvestmentContext(DbContextOptions<InvestmentContext> options) : InvestmentContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            modelBuilder.Entity<Movement>().Property(m => m.Id).HasConversion(id => id.Value, value => MovementId.Load(value));
        }
    }

    private static TestInvestmentContext NewContext(string databaseName)
        => new(new DbContextOptionsBuilder<InvestmentContext>().UseInMemoryDatabase(databaseName).Options);

    private static async Task<Ticker> NewTickerAsync(string code)
    {
        var validator = new Mock<ITickerValidator>();
        validator
            .Setup(v => v.ValidateCreationAsync(It.IsAny<Ticker>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var (result, ticker) = await Ticker.NewAsync(TickerId.New(), code, 10, validator.Object, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        return ticker ?? throw new InvalidOperationException("The ticker was not created.");
    }

    [Fact]
    public async Task Query_ShouldHideSoftDeletedTickersUnlessFilterIsIgnored()
    {
        var database = Guid.NewGuid().ToString();
        var cancellationToken = TestContext.Current.CancellationToken;
        var kept = await NewTickerAsync("KEEP3");
        var removed = await NewTickerAsync("GONE3");

        await using (var writer = NewContext(database))
        {
            writer.Tickers.AddRange(kept, removed);
            writer.Entry(removed).Property(nameof(Ticker.IsDeleted)).CurrentValue = true;
            await writer.SaveChangesAsync(cancellationToken);
        }

        await using var reader = NewContext(database);

        var visible = await reader.Tickers.AsNoTracking().Select(t => t.Code).ToListAsync(cancellationToken);
        var all = await reader.Tickers.IgnoreQueryFilters().AsNoTracking().Select(t => t.Code).ToListAsync(cancellationToken);

        visible.Should().Equal("KEEP3");
        all.Should().BeEquivalentTo("KEEP3", "GONE3");
    }

    [Fact]
    public async Task Model_ShouldHaveQueryFilterAndIsDeletedIndexOnSoftDeletableEntities()
    {
        await using var context = NewContext(Guid.NewGuid().ToString());

        var entityType = context.Model.FindEntityType(typeof(Ticker))
            ?? throw new InvalidOperationException("Ticker is not part of the model.");

        entityType.GetDeclaredQueryFilters().Should().ContainSingle();
        entityType.GetIndexes()
            .Should().ContainSingle(i => i.Properties.Count == 1 && i.Properties[0].Name == nameof(Ticker.IsDeleted));
    }
}
