using Akka.Actor;
using Andor.Assets.Application.Actors;
using Andor.Assets.Application.Commands;
using Andor.Assets.Domain.Investments.Areas;
using Andor.Assets.Domain.Investments.Areas.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.ComponentTests.Application;

public sealed class AreaManagerActorTests
{
    private static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(10);

    private static CreateAreaCommand CreateCommand(AreaId id, string name)
        => new(id, name, new ApplicationUser(Guid.NewGuid(), "group", true, "tenant"), TestContext.Current.CancellationToken);

    [Fact]
    public async Task CreateAreaCommand_ForwardsToAChildActorAndRepliesToTheCaller()
    {
        await using var host = new ActorTestHost();
        var manager = host.System.ActorOf(Props.Create(() => new AreaManagerActor(host.Services)));
        var id = AreaId.New();

        var (result, area) = await manager.Ask<(DomainResult, Area?)>(CreateCommand(id, "Real estate"), AskTimeout, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        area!.Id.Should().Be(id);
        area.Name.Value.Should().Be("Real estate");
    }

    [Fact]
    public async Task CreateAreaCommand_ForAnIdThatAlreadyHasAChild_ReusesTheChild()
    {
        await using var host = new ActorTestHost();
        var manager = host.System.ActorOf(Props.Create(() => new AreaManagerActor(host.Services)));
        var id = AreaId.New();
        await manager.Ask<(DomainResult, Area?)>(CreateCommand(id, "First"), AskTimeout, TestContext.Current.CancellationToken);
        var second = CreateCommand(id, "Second");

        manager.Tell(second);
        await host.FlushAsync(manager);

        // The reused child is already Ready, so it no longer handles creation.
        host.Unhandled.Should().Contain(second);
    }

    [Fact]
    public async Task CreateAreaCommand_ForDifferentIds_CreatesIndependentAreas()
    {
        await using var host = new ActorTestHost();
        var manager = host.System.ActorOf(Props.Create(() => new AreaManagerActor(host.Services)));

        var (_, first) = await manager.Ask<(DomainResult, Area?)>(CreateCommand(AreaId.New(), "One"), AskTimeout, TestContext.Current.CancellationToken);
        var (_, second) = await manager.Ask<(DomainResult, Area?)>(CreateCommand(AreaId.New(), "Two"), AskTimeout, TestContext.Current.CancellationToken);

        first!.Id.Should().NotBe(second!.Id);
        first.Name.Value.Should().Be("One");
        second.Name.Value.Should().Be("Two");
    }
}
