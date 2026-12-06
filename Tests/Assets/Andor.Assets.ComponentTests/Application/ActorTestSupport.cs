using Akka.Actor;
using Akka.Event;
using Andor.Assets.Domain.Investments.Areas.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Andor.Assets.ComponentTests.Application;

/// <summary>Records the messages an actor system could not deliver to any handler.</summary>
internal sealed class UnhandledCollector : ReceiveActor
{
    public UnhandledCollector(List<object> sink)
    {
        Receive<UnhandledMessage>(m => sink.Add(m.Message));
    }
}

/// <summary>Builds the actor system and DI scope the Assets actors need, with a mocked area repository.</summary>
internal sealed class ActorTestHost : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly List<object> _unhandled = [];

    public ActorTestHost()
    {
        Repository = new Mock<ICommandsAreaRepository>();
        Services = new ServiceCollection()
            .AddSingleton(Repository.Object)
            .BuildServiceProvider();
        System = ActorSystem.Create("assets-tests-" + Guid.NewGuid().ToString("N"));
        var collector = System.ActorOf(Props.Create(() => new UnhandledCollector(_unhandled)));
        System.EventStream.Subscribe(collector, typeof(UnhandledMessage));
    }

    public Mock<ICommandsAreaRepository> Repository { get; }
    public ServiceProvider Services { get; }
    public ActorSystem System { get; }

    /// <summary>Messages nobody handled so far; call <see cref="FlushAsync"/> first to make it complete.</summary>
    public IReadOnlyList<object> Unhandled
    {
        get { lock (_gate) { return [.. _unhandled]; } }
    }

    /// <summary>
    /// Sends a marker no actor handles and waits until it shows up as unhandled; mailboxes are ordered, so every
    /// message sent to <paramref name="target"/> before the call was processed by then.
    /// </summary>
    public async Task FlushAsync(IActorRef target)
    {
        var marker = new FlushMarker();
        target.Tell(marker);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!Unhandled.Contains(marker))
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The flush marker was never reported as unhandled.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await System.Terminate();
        await Services.DisposeAsync();
    }

    private sealed record FlushMarker;
}
