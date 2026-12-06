using Andor.Assets.Domain.Investments.Movements;
using Andor.Assets.Domain.Investments.Movements.ValueObjects;
using Andor.Assets.Domain.Investments.Tickers;
using Andor.Assets.Domain.Investments.Tickers.ValueObjects;
using Andor.Assets.Infrastructure;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Assets.ComponentTests;

/// <summary>The Upsert helpers and the design-time factory of <see cref="InvestmentContext"/>.</summary>
public sealed class InvestmentContextUpsertTests
{
    /// <summary>
    /// The production model leaves <see cref="Movement"/> unmapped (no id conversion), which EF rejects when the model is
    /// built; this subclass only completes that mapping so the context can be used.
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
        var (_, ticker) = await Ticker.NewAsync(TickerId.New(), code, 1, validator.Object, TestContext.Current.CancellationToken);
        return ticker ?? throw new InvalidOperationException("The ticker was not created.");
    }

    [Fact]
    public async Task Upsert_WhenEntityIsDetached_AddsItAndPersistsOnSave()
    {
        var database = Guid.NewGuid().ToString();
        var ticker = await NewTickerAsync("BBAS3");

        await using (var writer = NewContext(database))
        {
            writer.Upsert(ticker);
            writer.Entry(ticker).State.Should().Be(EntityState.Added);
            await writer.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var reader = NewContext(database);
        (await reader.Tickers.AsNoTracking().Select(t => t.Code).ToListAsync(TestContext.Current.CancellationToken))
            .Should().Equal("BBAS3");
    }

    [Fact]
    public async Task Upsert_WhenEntityIsAlreadyTracked_KeepsItsState()
    {
        var ticker = await NewTickerAsync("WEGE3");
        await using var context = NewContext(Guid.NewGuid().ToString());
        context.Tickers.Add(ticker);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        context.Upsert(ticker);

        context.Entry(ticker).State.Should().Be(EntityState.Unchanged);
    }

    [Fact]
    public async Task UpsertRange_AddsOnlyTheDetachedEntities()
    {
        var tracked = await NewTickerAsync("TRACK3");
        var fresh = await NewTickerAsync("FRESH3");
        await using var context = NewContext(Guid.NewGuid().ToString());
        context.Tickers.Add(tracked);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        context.UpsertRange([tracked, fresh]);

        context.Entry(tracked).State.Should().Be(EntityState.Unchanged);
        context.Entry(fresh).State.Should().Be(EntityState.Added);
    }

    [Fact]
    public void DesignTimeFactory_CreatesAContext()
    {
        using var context = new InvestmentContextFactory().CreateDbContext([]);

        context.Should().NotBeNull();
    }
}
