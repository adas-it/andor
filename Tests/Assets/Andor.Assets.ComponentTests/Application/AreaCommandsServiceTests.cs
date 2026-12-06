using Akka.Actor;
using Akka.Hosting;
using Andor.Assets.Application;
using Andor.Assets.Application.Actors;
using Andor.Assets.Application.Commands;
using Andor.Assets.Domain.Investments.Areas;
using Andor.Assets.Domain.Investments.Areas.ValueObjects;
using Andor.Authorizations.Domain;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.ComponentTests.Application;

public sealed class AreaCommandsServiceTests : IAsyncLifetime
{
    private ActorSystem _system = null!;

    public ValueTask InitializeAsync()
    {
        _system = ActorSystem.Create("assets-service-" + Guid.NewGuid().ToString("N"));
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _system.Terminate();

    /// <summary>An actor standing in for the area manager that always answers with the given outcome.</summary>
    private sealed class StubManager : ReceiveActor
    {
        public StubManager(DomainResult result, Area? area)
        {
            Receive<CreateAreaCommand>(_ => Sender.Tell((result, area)));
        }
    }

    private AreaCommandsService NewService(DomainResult result, Area? area)
    {
        var stub = _system.ActorOf(Props.Create(() => new StubManager(result, area)));
        var registry = new ActorRegistry();
        registry.Register<AreaManagerActor>(stub);
        return new AreaCommandsService(registry);
    }

    private static CreateAreaCommand Command(AreaId id)
        => new(id, "Crypto", new ApplicationUser(Guid.NewGuid(), "group", true, "tenant"), TestContext.Current.CancellationToken);

    [Fact]
    public async Task CreateAreaAsync_WhenTheActorSucceeds_ReturnsTheMappedArea()
    {
        var id = AreaId.New();
        var (_, area) = await Area.NewAsync(id, "Crypto", Guid.NewGuid(), TestContext.Current.CancellationToken);
        var service = NewService(DomainResult.Success(), area);

        var response = await service.CreateAreaAsync(Command(id));

        response.IsSuccess.Should().BeTrue();
        response.Data.Should().NotBeNull();
        response.Data!.Id.Should().Be(id.ToString());
        response.Data.Name.Should().Be("Crypto");
    }

    [Fact]
    public async Task CreateAreaAsync_WhenTheActorSucceedsWithoutAnArea_ReturnsNoData()
    {
        var service = NewService(DomainResult.Success(), null);

        var response = await service.CreateAreaAsync(Command(AreaId.New()));

        response.IsSuccess.Should().BeTrue();
        response.Data.Should().BeNull();
    }

    [Fact]
    public async Task CreateAreaAsync_WhenTheActorFails_ReturnsTheMappedErrorsAndNoData()
    {
        var failure = DomainResult.Failure([new Notification("Name", "invalid", CommonErrorCodes.Validation)]);
        var service = NewService(failure, null);

        var response = await service.CreateAreaAsync(Command(AreaId.New()));

        response.IsFailure.Should().BeTrue();
        response.Errors.Should().ContainSingle();
        response.Data.Should().BeNull();
    }
}
