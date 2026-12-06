using Andor.Accounts.Domain.Members;
using Andor.Accounts.Service.Consumers;
using Andor.Foundation.Domain.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Accounts.ComponentTests.Consumers;

public sealed class MemberProfileSyncConsumerTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private readonly ServiceBusHarness _bus = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private MemberProfileSyncConsumer NewConsumer()
        => new(_bus.Client,
            Options.Create(new MemberProfileSyncSubscriptionOptions { TopicName = "andor-users-events", SubscriptionName = "accounts" }),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<MemberProfileSyncConsumer>.Instance);

    private async Task<MemberProfile?> ProfileOfAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var profiles = await scope.ServiceProvider.GetRequiredService<IMemberProfileRepository>()
            .GetManyAsync([userId], TestContext.Current.CancellationToken);
        return profiles.GetValueOrDefault(userId);
    }

    private static object UserEvent(string eventName, Guid userId, string? first, string? last)
        => new { EventName = eventName, Id = Guid.Empty, UserId = userId, FirstName = first, LastName = last };

    [Fact]
    public async Task AUserCreatedEvent_GivesTheMemberADisplayName()
    {
        var userId = Guid.NewGuid();

        var message = await _bus.DeliverAsync(NewConsumer(), "UserCreatedDomainEvent",
            ServiceBusHarness.Json(UserEvent("UserCreatedDomainEvent", userId, "Ana", "Silva")), TestContext.Current.CancellationToken);

        var profile = await ProfileOfAsync(userId);
        Assert.NotNull(profile);
        Assert.Equal("Ana Silva", profile.Name);
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public async Task AUserUpdatedEvent_RenamesTheMember()
    {
        var userId = Guid.NewGuid();
        var consumer = NewConsumer();
        _ = await _bus.DeliverAsync(consumer, "UserCreatedDomainEvent",
            ServiceBusHarness.Json(UserEvent("UserCreatedDomainEvent", userId, "Ana", "Silva")), TestContext.Current.CancellationToken);

        _ = await _bus.DeliverAsync(consumer, "UserUpdatedDomainEvent",
            ServiceBusHarness.Json(UserEvent("UserUpdatedDomainEvent", userId, "Ana", "Souza")), TestContext.Current.CancellationToken);

        var profile = await ProfileOfAsync(userId);
        Assert.NotNull(profile);
        Assert.Equal("Ana Souza", profile.Name);
    }

    [Fact]
    public async Task WithoutAUserIdInTheBody_TheEventsAggregateIdIsTheUser()
    {
        var userId = Guid.NewGuid();
        var body = new { EventName = "UserCreatedDomainEvent", Id = userId, FirstName = "Bia", LastName = (string?)null };

        _ = await _bus.DeliverAsync(NewConsumer(), "UserCreatedDomainEvent", ServiceBusHarness.Json(body),
            TestContext.Current.CancellationToken);

        var profile = await ProfileOfAsync(userId);
        Assert.NotNull(profile);
        Assert.Equal("Bia", profile.Name);
    }

    [Fact]
    public async Task AnEventWithoutAnyUserId_IsDeadLettered()
    {
        var message = await _bus.DeliverAsync(NewConsumer(), "UserCreatedDomainEvent",
            ServiceBusHarness.Json(UserEvent("UserCreatedDomainEvent", Guid.Empty, "Ana", "Silva")), TestContext.Current.CancellationToken);

        _bus.Receiver.Verify(r => r.DeadLetterMessageAsync(message, "UserCreated without a user id", null, It.IsAny<CancellationToken>()), Times.Once());
        _bus.VerifyCompleted(message, Times.Never());
    }

    [Fact]
    public async Task OtherUserEvents_AreCompletedWithoutCreatingAProfile()
    {
        var userId = Guid.NewGuid();

        var message = await _bus.DeliverAsync(NewConsumer(), "UserDeletedDomainEvent",
            ServiceBusHarness.Json(UserEvent("UserDeletedDomainEvent", userId, "Ana", "Silva")), TestContext.Current.CancellationToken);

        Assert.Null(await ProfileOfAsync(userId));
        _bus.VerifyCompleted(message, Times.Once());
    }

    [Fact]
    public void MissingSubscriptionSettings_StopTheServiceFromStarting()
    {
        var create = () => new MemberProfileSyncConsumer(_bus.Client, Options.Create(new MemberProfileSyncSubscriptionOptions()),
            _factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<MemberProfileSyncConsumer>.Instance);

        _ = Assert.Throws<InvalidOperationException>(create);
    }

    [Fact]
    public async Task StartingAndStoppingTheService_DrivesTheProcessor()
    {
        var consumer = NewConsumer();

        await consumer.StartAsync(TestContext.Current.CancellationToken);
        await _bus.WaitForProcessingStartAsync(TestContext.Current.CancellationToken);
        await consumer.StopAsync(TestContext.Current.CancellationToken);

        _bus.Processor.Verify(p => p.StartProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
        _bus.Processor.Verify(p => p.StopProcessingAsync(It.IsAny<CancellationToken>()), Times.Once());
    }
}
