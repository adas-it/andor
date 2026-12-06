using Andor.Accounts.Domain.Members;
using Andor.Foundation.Domain.Events;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.Service.Consumers;

// Consumer-owned shape of the Users event: only the fields this module reads.
internal sealed record UserCreatedMessage(Guid UserId, string? FirstName, string? LastName);

public sealed class MemberProfileSyncSubscriptionOptions
{
    public const string SectionName = "MemberProfileSyncSubscription";

    public string TopicName { get; set; } = string.Empty;

    public string SubscriptionName { get; set; } = string.Empty;
}

/// <summary>
/// Keeps <see cref="MemberProfile"/> (members' display names) from the Users topic ("andor-users-events",
/// <c>UserCreatedDomainEvent</c>). Upserts are idempotent; failures are abandoned for a retry.
/// </summary>
public sealed class MemberProfileSyncConsumer : BackgroundService
{
    private readonly ServiceBusProcessor _processor;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MemberProfileSyncConsumer> _logger;

    public MemberProfileSyncConsumer(
        ServiceBusClient client,
        IOptions<MemberProfileSyncSubscriptionOptions> options,
        IServiceScopeFactory scopeFactory,
        ILogger<MemberProfileSyncConsumer> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(options.Value.TopicName) || string.IsNullOrWhiteSpace(options.Value.SubscriptionName))
        {
            throw new InvalidOperationException(
                "MemberProfileSyncSubscription:TopicName and SubscriptionName must be configured.");
        }

        _processor = client.CreateProcessor(options.Value.TopicName, options.Value.SubscriptionName,
            new ServiceBusProcessorOptions { AutoCompleteMessages = false });
        _processor.ProcessMessageAsync += ProcessMessageAsync;
        _processor.ProcessErrorAsync += ProcessErrorAsync;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _processor.StartProcessingAsync(stoppingToken);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown: the stopping token was cancelled.
        }
        finally
        {
            await _processor.StopProcessingAsync(CancellationToken.None);
        }
    }

    private async Task ProcessMessageAsync(ProcessMessageEventArgs args)
    {
        var domainEvent = args.Message.Body.ToObjectFromJson<DomainEvent>();
        // Created and updated carry the same fields: both upsert the member's display name.
        if (domainEvent is not { EventName: "UserCreatedDomainEvent" or "UserUpdatedDomainEvent" })
        {
            await args.CompleteMessageAsync(args.Message, args.CancellationToken);
            return;
        }

        var message = args.Message.Body.ToObjectFromJson<UserCreatedMessage>()
            ?? throw new InvalidOperationException("The service bus message body is empty.");
        var userId = message.UserId != Guid.Empty ? message.UserId : domainEvent.Id;
        if (userId == Guid.Empty)
        {
            await args.DeadLetterMessageAsync(args.Message, "UserCreated without a user id", cancellationToken: args.CancellationToken);
            return;
        }

        using var scope = _scopeFactory.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IMemberProfileRepository>()
            .UpsertAsync(userId, message.FirstName, message.LastName, args.CancellationToken);

        await args.CompleteMessageAsync(args.Message, args.CancellationToken);
    }

    private Task ProcessErrorAsync(ProcessErrorEventArgs args)
    {
        _logger.LogError(args.Exception, "Error processing member profile sync message.");
        return Task.CompletedTask;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await _processor.DisposeAsync();
    }
}
