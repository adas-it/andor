using System.Globalization;
using Andor.Tasks.Domain;
using Microsoft.Extensions.Logging;

namespace Andor.Tasks.Application;

/// <summary>What Tasks asks Communications to send, in the shape of its <c>RequestNotificationInput</c>.</summary>
public sealed record TaskReminderNotice(
    string Type,
    Guid UserId,
    Dictionary<string, string> Values,
    string IdempotencyKey,
    string Trigger = "tasks.reminder");

public interface ITaskReminderSender
{
    Task SendAsync(TaskReminderNotice notice, CancellationToken cancellationToken);
}

public interface ITaskRemindersRunner
{
    /// <summary>Sends the reminders whose time has come and schedules the next one of the repeating tasks. Returns how many were sent.</summary>
    Task<int> RunAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The reminder is sent before its next date is saved: when the save fails the next run sends it again with the same
/// idempotency key, which Communications ignores.
/// </summary>
public sealed class TaskRemindersRunner(
    ITaskRepository repository,
    ITaskReminderSender sender,
    TimeProvider timeProvider,
    ILogger<TaskRemindersRunner> logger) : ITaskRemindersRunner
{
    public const string NoticeType = "task-reminder";
    public const int BatchSize = 100;

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var sent = 0;
        foreach (var task in await repository.GetDueRemindersAsync(utcNow, BatchSize, cancellationToken))
        {
            try
            {
                if (NoticeOf(task) is { } notice)
                {
                    await sender.SendAsync(notice, cancellationToken);
                    sent++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Reminder of task {TaskId} was not sent; it is tried again on the next run.", task.Id);
                continue;
            }

            task.MarkReminderSent(utcNow);
            if (!await repository.TrySaveChangesAsync(cancellationToken))
            {
                // Someone changed the task meanwhile: the next run reads it again.
                break;
            }
        }

        return sent;
    }

    public static TaskReminderNotice? NoticeOf(PlanningTask task)
    {
        if (task.RemindAtUtc is not { } instant || task.Reminder is not { } reminder || task.ReminderRecipientId is not { } recipient)
        {
            return null;
        }

        // The day is only worth saying when the notice comes before it.
        var text = reminder.Text ?? task.Title;
        if (reminder.DaysBefore > 0)
        {
            var remindedOn = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(instant, TimeZoneInfo.FindSystemTimeZoneById(reminder.TimeZone)));
            text = $"{text} ({remindedOn.AddDays(reminder.DaysBefore).ToString("dd/MM", CultureInfo.InvariantCulture)})";
        }

        return new TaskReminderNotice(
            NoticeType,
            recipient,
            new Dictionary<string, string>
            {
                ["<text>"] = text,
                ["<task_id>"] = task.Id.ToString(),
                ["<account_id>"] = task.AccountId.ToString(),
                ["<path>"] = $"/tasks?account={task.AccountId}&task={task.Id}",
            },
            $"task-reminder:{task.Id:N}:{instant:yyyyMMddHHmm}");
    }
}
