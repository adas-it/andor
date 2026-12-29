using Andor.Tasks.Application;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Andor.Tasks.Binder;

public sealed class TasksAccountDeletedSubscriptionOptions
{
    public const string SectionName = "AccountDeletedSubscription";

    public string TopicName { get; set; } = "andor-accounts-events";
    public string SubscriptionName { get; set; } = "tasks-account-deleted";
}

internal sealed class TasksAccountDeletedConsumer(
    IServiceProvider serviceProvider,
    IOptions<TasksAccountDeletedSubscriptionOptions> options,
    IServiceScopeFactory scopeFactory,
    ILogger<TasksAccountDeletedConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var client = serviceProvider.GetService<ServiceBusClient>();
        if (client is null || string.IsNullOrWhiteSpace(options.Value.TopicName) || string.IsNullOrWhiteSpace(options.Value.SubscriptionName))
        {
            logger.LogWarning("{Section} is not configured: Tasks account-deleted consumer will stay idle.", TasksAccountDeletedSubscriptionOptions.SectionName);
            return;
        }

        await using var processor = client.CreateProcessor(options.Value.TopicName, options.Value.SubscriptionName);
        processor.ProcessMessageAsync += ProcessAsync;
        processor.ProcessErrorAsync += args =>
        {
            logger.LogError(args.Exception, "{Section} consumer error ({Source}).", TasksAccountDeletedSubscriptionOptions.SectionName, args.ErrorSource);
            return Task.CompletedTask;
        };

        await processor.StartProcessingAsync(stoppingToken);
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown.
        }
        finally
        {
            await processor.StopProcessingAsync(CancellationToken.None);
        }
    }

    private async Task ProcessAsync(ProcessMessageEventArgs args)
    {
        if (args.Message.Subject == AccountDeletedMessage.Subject)
        {
            var deleted = args.Message.Body.ToObjectFromJson<AccountDeletedMessage>();
            if (deleted is not null)
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ITasksDataEraser>().EraseAsync(deleted.Id, args.CancellationToken);
            }
        }
        else if (args.Message.Subject == MovementEditedMessage.Subject)
        {
            var edited = args.Message.Body.ToObjectFromJson<MovementEditedMessage>();
            if (edited is not null && edited.FinancialMovementId != Guid.Empty)
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ITasksService>().SyncMovementChangedAsync(
                    edited.Id,
                    edited.FinancialMovementId,
                    edited.Status == 1,
                    edited.Value,
                    DateOnly.FromDateTime(edited.Date),
                    edited.UserId,
                    args.CancellationToken);
            }
        }
        else if (args.Message.Subject == MovementRemovedMessage.Subject)
        {
            var removed = args.Message.Body.ToObjectFromJson<MovementRemovedMessage>();
            if (removed is not null && removed.FinancialMovementId != Guid.Empty)
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ITasksService>().SyncMovementRemovedAsync(
                    removed.Id,
                    removed.FinancialMovementId,
                    args.CancellationToken);
            }
        }
        else if (args.Message.Subject == MemberRemovedMessage.Subject)
        {
            var removed = args.Message.Body.ToObjectFromJson<MemberRemovedMessage>();
            if (removed?.AccountHistory?.RefId is { } memberId && memberId != Guid.Empty)
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ITasksService>().OnMemberRemovedAsync(
                    removed.Id,
                    memberId,
                    args.CancellationToken);
            }
        }
        else if (args.Message.Subject == AssetDeletedMessage.Subject)
        {
            var deleted = args.Message.Body.ToObjectFromJson<AssetDeletedMessage>();
            if (deleted is not null && deleted.AssetId != Guid.Empty)
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ITasksService>().OnSubjectDeletedAsync(
                    deleted.AccountId,
                    Andor.Tasks.Domain.PlanSubjectType.Asset,
                    deleted.AssetId,
                    args.CancellationToken);
            }
        }
        else if (args.Message.Subject == GoalDeletedMessage.Subject)
        {
            var deleted = args.Message.Body.ToObjectFromJson<GoalDeletedMessage>();
            if (deleted is not null && deleted.GoalId != Guid.Empty)
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ITasksService>().OnSubjectDeletedAsync(
                    deleted.AccountId,
                    Andor.Tasks.Domain.PlanSubjectType.Project,
                    deleted.GoalId,
                    args.CancellationToken);
            }
        }

        await args.CompleteMessageAsync(args.Message, args.CancellationToken);
    }
}

internal sealed record MovementEditedMessage
{
    public const string Subject = "AccountFinancialMovementEditedDomainEvent";

    public Guid Id { get; init; }
    public Guid FinancialMovementId { get; init; }
    public Guid UserId { get; init; }
    public DateTime Date { get; init; }
    public decimal Value { get; init; }
    public int Status { get; init; }
}

internal sealed record MovementRemovedMessage
{
    public const string Subject = "AccountFinancialMovementRemovedDomainEvent";

    public Guid Id { get; init; }
    public Guid FinancialMovementId { get; init; }
}

internal sealed record MemberRemovedMessage
{
    public const string Subject = "AccountMemberRemovedDomainEvent";

    public Guid Id { get; init; }

    /// <summary>The event's UserId is who did it; the person who left is the subject of the history entry.</summary>
    public MemberRemovedHistory? AccountHistory { get; init; }
}

internal sealed record MemberRemovedHistory(Guid? RefId);

internal sealed record AssetDeletedMessage
{
    public const string Subject = "AssetDeletedEvent";

    public Guid AccountId { get; init; }
    public Guid AssetId { get; init; }
}

internal sealed record GoalDeletedMessage
{
    public const string Subject = "GoalDeletedEvent";

    public Guid AccountId { get; init; }
    public Guid GoalId { get; init; }
}
