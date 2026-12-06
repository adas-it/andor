using Andor.Assets.Domain.Investments.Areas;
using Andor.Assets.Domain.Investments.Areas.ValueObjects;
using Andor.Assets.Infrastructure;

namespace Andor.Assets.ComponentTests.Infrastructure;

/// <summary>The in-memory area store used by <see cref="CommandsAreaRepository"/>.</summary>
public sealed class CommandsAreaRepositoryTests
{
    private static async Task<Area> NewAreaAsync(AreaId id, string name)
    {
        var (_, area) = await Area.NewAsync(id, name, Guid.NewGuid(), TestContext.Current.CancellationToken);
        return area ?? throw new InvalidOperationException("The area was not created.");
    }

    [Fact]
    public async Task GetByIdAsync_WhenAreaWasNeverPersisted_ReturnsNull()
    {
        var repository = new CommandsAreaRepository();

        var found = await repository.GetByIdAsync(AreaId.New(), TestContext.Current.CancellationToken);

        found.Should().BeNull();
    }

    [Fact]
    public async Task PersistAsync_ThenGetByIdAsync_ReturnsThePersistedArea()
    {
        var repository = new CommandsAreaRepository();
        var area = await NewAreaAsync(AreaId.New(), "Stocks");

        await repository.PersistAsync(area, TestContext.Current.CancellationToken);
        var found = await repository.GetByIdAsync(area.Id, TestContext.Current.CancellationToken);

        found.Should().BeSameAs(area);
    }

    [Fact]
    public async Task PersistAsync_WhenIdAlreadyExists_ReplacesTheStoredArea()
    {
        var repository = new CommandsAreaRepository();
        var id = AreaId.New();
        var first = await NewAreaAsync(id, "First");
        var second = await NewAreaAsync(id, "Second");

        await repository.PersistAsync(first, TestContext.Current.CancellationToken);
        await repository.PersistAsync(second, TestContext.Current.CancellationToken);
        var found = await repository.GetByIdAsync(id, TestContext.Current.CancellationToken);

        found.Should().BeSameAs(second);
    }
}
