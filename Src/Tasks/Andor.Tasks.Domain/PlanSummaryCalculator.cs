namespace Andor.Tasks.Domain;

public sealed record PlanOccurrence(
    PlanningTask Task,
    DateOnly Date,
    decimal Value,
    bool Projected);

public sealed record MonthlySavingResult(
    decimal Amount,
    int Deposits,
    DateOnly? DueDate,
    Guid? TaskId,
    decimal Needed);

public sealed record PlanSummaryCalculation(
    PlanSubjectType SubjectType,
    Guid SubjectId,
    DateOnly PeriodEnd,
    decimal ToPay,
    decimal Paid,
    decimal Total,
    decimal SavedOnAccount,
    decimal SavedLinkedParts,
    decimal Missing,
    MonthlySavingResult Monthly,
    int TasksDone,
    int TasksTotal,
    Guid? NextTaskId,
    Guid? NextBillId,
    string Status,
    IReadOnlyList<PlanOccurrence> Occurrences);

/// <summary>
/// Pure domain calculator for Planning v2 plan summaries, occurrences, monthly saving, and calendar projections.
/// Ported from the reference specification in <c>prototype/src/modelo/plan.ts</c>.
/// </summary>
public static class PlanSummaryCalculator
{
    public static DateOnly AddMonthsClamped(DateOnly date, int months, int? anchorDay = null)
    {
        var totalMonths = (date.Year * 12) + (date.Month - 1) + months;
        var year = totalMonths / 12;
        var month = (totalMonths % 12) + 1;
        var desiredDay = anchorDay ?? date.Day;
        var day = Math.Min(desiredDay, DateTime.DaysInMonth(year, month));
        return new DateOnly(year, month, day);
    }

    public static DateOnly NextDue(DateOnly dueDate, TaskRepeat repeat, int step, byte? anchorDay = null)
    {
        var months = repeat == TaskRepeat.Yearly ? step * 12 : step;
        return AddMonthsClamped(dueDate, months, anchorDay ?? dueDate.Day);
    }

    public static int DepositsUntil(DateOnly dueDate, DateOnly today)
    {
        var n = 1;
        while (n < 1200 && AddMonthsClamped(today, n) <= dueDate)
        {
            n += 1;
        }

        return n;
    }

    public static List<PlanOccurrence> GetOccurrences(
        PlanningTask task,
        DateOnly untilExclusive,
        IReadOnlyCollection<PlanningTask> siblings)
    {
        var value = task.ExpectedAmount ?? 0m;
        if (task.DoneAt.HasValue || value <= 0m || !task.DueDate.HasValue)
        {
            return [];
        }

        var list = new List<PlanOccurrence>
        {
            new(task, task.DueDate.Value, decimal.Round(value, 2, MidpointRounding.AwayFromZero), Projected: false)
        };

        if (task.Repeat == TaskRepeat.None || siblings.Any(s => s.PreviousTaskId == task.Id))
        {
            return list;
        }

        var anchor = task.AnchorDay ?? (byte)task.DueDate.Value.Day;
        for (var k = 1; k < 1200; k += 1)
        {
            var nextDate = NextDue(task.DueDate.Value, task.Repeat, k, anchor);
            if (nextDate >= untilExclusive || (task.RepeatUntil.HasValue && nextDate > task.RepeatUntil.Value))
            {
                break;
            }

            list.Add(new PlanOccurrence(task, nextDate, decimal.Round(value, 2, MidpointRounding.AwayFromZero), Projected: true));
        }

        return list;
    }

    public static List<PlanOccurrence> GetScopeOccurrences(
        PlanSubjectType subjectType,
        IReadOnlyCollection<PlanningTask> tasks,
        DateOnly today,
        DateOnly? projectEnd)
    {
        var horizon = AddMonthsClamped(today, 12);
        var untilExclusive = subjectType == PlanSubjectType.Project && projectEnd.HasValue
            ? projectEnd.Value.AddDays(1)
            : horizon;

        var result = new List<PlanOccurrence>();
        foreach (var t in tasks)
        {
            var occs = GetOccurrences(t, untilExclusive, tasks);
            foreach (var o in occs)
            {
                if (subjectType == PlanSubjectType.Project || o.Date < horizon)
                {
                    result.Add(o);
                }
            }
        }

        result.Sort((a, b) =>
        {
            var cmp = a.Date.CompareTo(b.Date);
            return cmp != 0 ? cmp : a.Task.Id.CompareTo(b.Task.Id);
        });
        return result;
    }

    public static MonthlySavingResult ComputeMonthlySaving(
        IReadOnlyList<PlanOccurrence> orderedOccurrences,
        decimal saved,
        DateOnly today)
    {
        var best = new MonthlySavingResult(0m, 0, null, null, 0m);
        var acc = 0m;

        for (var i = 0; i < orderedOccurrences.Count; i += 1)
        {
            var o = orderedOccurrences[i];
            acc = decimal.Round(acc + o.Value, 2, MidpointRounding.AwayFromZero);

            if (i + 1 < orderedOccurrences.Count && orderedOccurrences[i + 1].Date == o.Date)
            {
                continue;
            }

            var deposits = DepositsUntil(o.Date, today);
            var raw = (acc - saved) / deposits;
            if (raw <= 0m)
            {
                continue;
            }

            var cents = Math.Ceiling((double)(raw * 100m) - 1e-6);
            var monthly = decimal.Round((decimal)cents / 100m, 2, MidpointRounding.AwayFromZero);
            if (monthly > best.Amount)
            {
                best = new MonthlySavingResult(monthly, deposits, o.Date, o.Task.Id, acc);
            }
        }

        return best;
    }

    public static PlanSummaryCalculation ComputeSummary(
        PlanSubjectType subjectType,
        Guid subjectId,
        IReadOnlyCollection<PlanningTask> subjectTasks,
        decimal reservationSum,
        decimal linkedPartsValue,
        DateOnly today,
        DateOnly? projectEnd,
        decimal paidOutsideTasks = 0m)
    {
        var horizon = AddMonthsClamped(today, 12);
        var periodEnd = subjectType == PlanSubjectType.Project && projectEnd.HasValue
            ? projectEnd.Value
            : horizon;

        var occurrences = GetScopeOccurrences(subjectType, subjectTasks, today, projectEnd);
        var toPay = decimal.Round(occurrences.Sum(o => o.Value), 2, MidpointRounding.AwayFromZero);
        var paid = decimal.Round(Math.Max(0m, subjectTasks.Sum(t => t.PaidAmount ?? 0m) + paidOutsideTasks), 2, MidpointRounding.AwayFromZero);
        var total = decimal.Round(paid + toPay, 2, MidpointRounding.AwayFromZero);
        var onAccount = decimal.Round(Math.Max(0m, reservationSum), 2, MidpointRounding.AwayFromZero);
        var linkedParts = decimal.Round(Math.Max(0m, linkedPartsValue), 2, MidpointRounding.AwayFromZero);
        var saved = decimal.Round(onAccount + linkedParts, 2, MidpointRounding.AwayFromZero);
        var missing = decimal.Round(Math.Max(0m, toPay - saved), 2, MidpointRounding.AwayFromZero);

        var pending = subjectTasks
            .Where(t => !t.DoneAt.HasValue)
            .OrderBy(t => t.DueDate is null)
            .ThenBy(t => t.DueDate)
            .ThenBy(t => t.CreatedAt)
            .ToList();

        var nextTask = pending.FirstOrDefault();
        var nextBill = pending.FirstOrDefault(t => t.HasCost);
        var tasksDone = subjectTasks.Count(t => t.DoneAt.HasValue);
        var tasksTotal = subjectTasks.Count;

        string status;
        if (tasksTotal == 0)
        {
            status = "empty";
        }
        else if (pending.Count == 0)
        {
            status = "done";
        }
        else if (nextTask?.DueDate is { } nextDue && nextDue < today)
        {
            status = "late";
        }
        else if (nextBill?.DueDate is { } billDue
            && (billDue.DayNumber - today.DayNumber) <= 30
            && (nextBill.ExpectedAmount ?? 0m) > saved)
        {
            status = "dueSoon";
        }
        else if (toPay > 0m && missing == 0m)
        {
            status = "covered";
        }
        else if (tasksDone == 0 && saved == 0m)
        {
            status = "planning";
        }
        else
        {
            status = "inProgress";
        }

        var monthly = ComputeMonthlySaving(occurrences, saved, today);

        return new PlanSummaryCalculation(
            subjectType,
            subjectId,
            periodEnd,
            toPay,
            paid,
            total,
            onAccount,
            linkedParts,
            missing,
            monthly,
            tasksDone,
            tasksTotal,
            nextTask?.Id,
            nextBill?.Id,
            status,
            occurrences);
    }

    public static DateOnly ResolveClientToday(DateOnly? clientToday, DateOnly utcToday)
    {
        if (!clientToday.HasValue)
        {
            return utcToday;
        }

        return Math.Abs(clientToday.Value.DayNumber - utcToday.DayNumber) <= 1
            ? clientToday.Value
            : utcToday;
    }
}
