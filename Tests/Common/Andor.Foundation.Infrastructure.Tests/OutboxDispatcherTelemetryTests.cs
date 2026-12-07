using System.Linq.Expressions;
using Andor.Foundation.Application;
using Andor.Foundation.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using OpenTelemetry;

namespace Andor.Foundation.Infrastructure.Tests;

public class OutboxDispatcherTelemetryTests
{
    [Fact]
    public async Task ThePollIsLeftOutOfTelemetry_ButPublishingIsNot()
    {
        var database = Guid.NewGuid().ToString();
        var poll = new SuppressionProbe();
        await using (var seed = new OutboxTestContext(database))
        {
            seed.OutboxMessages.Add(new OutboxMessage { Type = typeof(Ping).AssemblyQualifiedName!, Content = "{}" });
            await seed.SaveChangesAsync(CancellationToken.None);
        }

        var published = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sender = new Mock<IMessageSenderInterface>();
        sender.Setup(s => s.PubSubSendAsync(It.IsAny<object>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(() => published.TrySetResult(Sdk.SuppressInstrumentation))
            .Returns(Task.CompletedTask);

        var provider = new Mock<IOutboxContextProvider>();
        provider.Setup(p => p.CreateContexts()).Returns(() => [new OutboxTestContext(database, poll)]);

        await using var services = new ServiceCollection()
            .AddSingleton(provider.Object)
            .AddSingleton(sender.Object)
            .BuildServiceProvider();
        using var dispatcher = new OutboxDispatcher(services.GetRequiredService<IServiceScopeFactory>(),
            new OutboxSignal(), new OutboxCircuitBreaker(), NullLogger<OutboxDispatcher>.Instance);

        await dispatcher.StartAsync(CancellationToken.None);
        var publishedWhileSuppressed = await published.Task.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        await dispatcher.StopAsync(CancellationToken.None);

        poll.Suppressed.Should().BeTrue();
        publishedWhileSuppressed.Should().BeFalse();
    }

    private sealed record Ping;

    /// <summary>Records whether telemetry was suppressed when the query was compiled for execution.</summary>
    private sealed class SuppressionProbe : IQueryExpressionInterceptor
    {
        public bool? Suppressed { get; private set; }

        public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
        {
            Suppressed = Sdk.SuppressInstrumentation;
            return queryExpression;
        }
    }

    private sealed class OutboxTestContext(string database, IInterceptor? interceptor = null)
        : PrincipalContext(Options(database, interceptor))
    {
        // Shared on purpose: contexts with and without the probe must see the same rows.
        private static readonly InMemoryDatabaseRoot Root = new();

        protected override string OutboxSchema => "Test";

        private static DbContextOptions Options(string database, IInterceptor? interceptor)
        {
            var builder = new DbContextOptionsBuilder<OutboxTestContext>().UseInMemoryDatabase(database, Root);
            if (interceptor is not null)
            {
                builder.AddInterceptors(interceptor);
            }

            return builder.Options;
        }
    }
}
