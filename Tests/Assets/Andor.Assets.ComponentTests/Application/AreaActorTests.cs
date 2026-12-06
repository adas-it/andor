using Akka.Actor;
using Andor.Assets.Application.Actors;
using Andor.Assets.Application.Commands;
using Andor.Assets.Domain.Investments.Areas;
using Andor.Assets.Domain.Investments.Areas.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Foundation.Domain.ValuesObjects;
using Moq;

namespace Andor.Assets.ComponentTests.Application;

public sealed class AreaActorTests
{
    private static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(10);

    private static ApplicationUser User(Guid? id = null) => new(id ?? Guid.NewGuid(), "group", true, "tenant");

    private static CreateAreaCommand CreateCommand(AreaId id, Guid userId, string name = "Stocks")
        => new(id, name, User(userId), TestContext.Current.CancellationToken);

    private static AddTickerCommand AddTickerCommand(AreaId id)
        => new(id, "PETR4", User(), TestContext.Current.CancellationToken);

    private static IActorRef NewActor(ActorTestHost host, AreaId id)
        => host.System.ActorOf(Props.Create(() => new AreaActor(id, host.Services)));

    private static async Task<Area> NewAreaAsync(AreaId id)
    {
        var (_, area) = await Area.NewAsync(id, "Existing", Guid.NewGuid(), TestContext.Current.CancellationToken);
        return area ?? throw new InvalidOperationException("The area was not created.");
    }

    [Fact]
    public async Task CreateAreaCommand_RepliesWithTheNewAreaOwnedByTheCurrentUser()
    {
        await using var host = new ActorTestHost();
        var id = AreaId.New();
        var userId = Guid.NewGuid();
        var actor = NewActor(host, id);

        var (result, area) = await actor.Ask<(DomainResult, Area?)>(CreateCommand(id, userId), AskTimeout, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        area.Should().NotBeNull();
        area!.Id.Should().Be(id);
        area.Name.Value.Should().Be("Stocks");
        area.Members.Should().Equal(userId);
    }

    [Fact]
    public async Task CreateAreaCommand_AfterTheAreaWasCreated_IsNoLongerHandled()
    {
        await using var host = new ActorTestHost();
        var id = AreaId.New();
        var actor = NewActor(host, id);
        await actor.Ask<(DomainResult, Area?)>(CreateCommand(id, Guid.NewGuid()), AskTimeout, TestContext.Current.CancellationToken);
        var second = CreateCommand(id, Guid.NewGuid(), "Duplicate");

        actor.Tell(second);
        await host.FlushAsync(actor);

        host.Unhandled.Should().Contain(second);
    }

    [Fact]
    public async Task AddTickerCommand_WhenSentBeforeCreation_IsStashedAndHandledOnceTheAreaIsReady()
    {
        await using var host = new ActorTestHost();
        var id = AreaId.New();
        var actor = NewActor(host, id);
        var addTicker = AddTickerCommand(id);

        actor.Tell(addTicker);
        await actor.Ask<(DomainResult, Area?)>(CreateCommand(id, Guid.NewGuid()), AskTimeout, TestContext.Current.CancellationToken);
        await host.FlushAsync(actor);

        host.Unhandled.Should().NotContain(addTicker);
    }

    [Fact]
    public async Task AddTickerCommand_WhenTheAreaIsReady_IsHandled()
    {
        await using var host = new ActorTestHost();
        var id = AreaId.New();
        var actor = NewActor(host, id);
        await actor.Ask<(DomainResult, Area?)>(CreateCommand(id, Guid.NewGuid()), AskTimeout, TestContext.Current.CancellationToken);
        var addTicker = AddTickerCommand(id);

        actor.Tell(addTicker);
        await host.FlushAsync(actor);

        host.Unhandled.Should().NotContain(addTicker);
    }

    private static async Task<IActorRef> NewActorAfterPreLoadAsync(ActorTestHost host, AreaId id, Area? existing)
    {
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Repository
            .Setup(r => r.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .Callback(() => loaded.TrySetResult())
            .ReturnsAsync(existing);
        var actor = NewActor(host, id);
        await loaded.Task.WaitAsync(AskTimeout, TestContext.Current.CancellationToken);
        return actor;
    }

    [Fact]
    public async Task PreLoad_WhenTheAreaAlreadyExists_StartsReadyAndStopsAcceptingCreation()
    {
        await using var host = new ActorTestHost();
        var id = AreaId.New();
        var actor = await NewActorAfterPreLoadAsync(host, id, await NewAreaAsync(id));
        var addTicker = AddTickerCommand(id);
        var create = CreateCommand(id, Guid.NewGuid());

        actor.Tell(addTicker);
        actor.Tell(create);
        await host.FlushAsync(actor);

        host.Unhandled.Should().Contain(create).And.NotContain(addTicker);
    }

    [Fact]
    public async Task PreLoad_WhenTheAreaDoesNotExist_KeepsAcceptingCreation()
    {
        await using var host = new ActorTestHost();
        var id = AreaId.New();
        var actor = await NewActorAfterPreLoadAsync(host, id, null);

        var (result, area) = await actor.Ask<(DomainResult, Area?)>(CreateCommand(id, Guid.NewGuid()), AskTimeout, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        area.Should().NotBeNull();
    }
}
