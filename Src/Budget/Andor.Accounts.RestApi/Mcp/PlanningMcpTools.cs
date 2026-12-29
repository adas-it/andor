using System.ComponentModel;
using System.Globalization;
using Andor.Accounts.Application.Planning;
using ModelContextProtocol.Server;

namespace Andor.Accounts.RestApi.Mcp;

/// <summary>
/// Tasks, investments, the summary for the IRS, assets and projects (docs/docs/domains/mcp.md). They live in other
/// services, called with the person's token; nothing is deleted from here.
/// </summary>
[McpServerToolType]
public sealed class PlanningMcpTools(McpAccess access, IPlanningModules modules)
{
    private const string AccountIdText = "Account id from list_accounts.";
    private const string DateText = "yyyy-MM-dd.";
    private const string Unknown = "The change may have been saved or not: read the list before trying again.";
    private const int MaxRows = 200;

    [McpServerTool(Name = "list_tasks", ReadOnly = true, Idempotent = true, OpenWorld = false, Title = "List tasks")]
    [Description("The tasks of an account: due date, expected cost, repetition, reminder, the asset or project each one is about, and whether its " +
                 "movement is planned, paid or missing. Up to 200, with the counts of all of them.")]
    public async Task<string> ListTasksAsync(
        [Description(AccountIdText)] string account_id,
        [Description("overdue, next_30_days, later, done, or open (all but done, the default).")] string status = "open",
        [Description("Only of this asset (id from list_assets).")] string? asset_id = null,
        [Description("Only of this project (id from list_projects).")] string? project_id = null,
        CancellationToken cancellationToken = default)
    {
        var bucket = PlanningWords.Number(PlanningWords.Buckets, status);
        if (bucket is null && !string.Equals(status, "open", StringComparison.OrdinalIgnoreCase))
        {
            return McpAccess.Error("invalid_status");
        }

        if (!TryId(asset_id, out var asset) || !TryId(project_id, out var project))
        {
            return McpAccess.Error("invalid_arguments");
        }

        return await ReadAsync<TaskList>(account_id, PlanningModule.Tasks, "tasks" + Query(("assetId", asset), ("goalId", project)), list =>
        {
            var items = list.Items.Where(t => bucket is null ? t.DoneAt is null : t.Bucket == bucket).ToList();
            return new
            {
                counts = new { overdue = list.OverdueCount, next30Days = list.Next30DaysCount, later = list.LaterCount, done = list.DoneCount },
                openTasksLimitOfThePlan = list.PlanLimit,
                truncated = items.Count > MaxRows,
                items = items.OrderBy(t => t.DueDate ?? DateOnly.MaxValue).Take(MaxRows).Select(TaskView),
            };
        }, cancellationToken);
    }

    [McpServerTool(Name = "list_investments", ReadOnly = true, Idempotent = true, OpenWorld = false, Title = "List investment accounts")]
    [Description("The investment (broker) accounts: balance, invested, yield and how the balance is divided by purpose. Each one has its " +
                 "own currency: never add different currencies.")]
    public Task<string> ListInvestmentsAsync([Description(AccountIdText)] string account_id, CancellationToken cancellationToken)
        => ReadAsync<List<BrokerItem>>(account_id, PlanningModule.Assets, "brokers", list => list.Select(InvestmentView), cancellationToken);

    [McpServerTool(Name = "get_investment", ReadOnly = true, Idempotent = true, OpenWorld = false, Title = "Investment account detail")]
    [Description("One investment account: its holdings (quantity, average price, current value) and the result of each year (sales, " +
                 "dividends, interest, fees). Prices are the last ones that the person entered or imported, not live quotes.")]
    public async Task<string> GetInvestmentAsync(
        [Description(AccountIdText)] string account_id,
        [Description("Id from list_investments.")] string investment_id,
        CancellationToken cancellationToken)
    {
        var allowed = await access.PlanningAsync(account_id, false, cancellationToken);
        if (allowed.Id is not { } id)
        {
            return allowed.Error!;
        }

        if (!Guid.TryParse(investment_id, out var broker))
        {
            return McpAccess.Error("not_found");
        }

        var detail = await modules.GetAsync<BrokerItem>(PlanningModule.Assets, id.Value, $"brokers/{broker}", cancellationToken);
        if (detail is not { Status: PlanningCallStatus.Ok, Data: { } item })
        {
            return Failed(detail);
        }

        var results = await modules.GetAsync<BrokerResults>(PlanningModule.Assets, id.Value, $"brokers/{broker}/results", cancellationToken);
        return McpAccess.Answer(new
        {
            investment = InvestmentView(item),
            holdings = (item.Holdings ?? []).Select(h => new
            {
                h.Ticker, h.Name, h.Isin, @class = h.ClassKey, h.Quantity, h.AveragePrice, h.Price, h.PriceDate, h.CurrentValue, h.RealizedResult,
                soldMoreThanBought = h.Oversold,
            }),
            resultsAvailable = results.Status == PlanningCallStatus.Ok,
            years = results.Data?.Years,
        });
    }

    [McpServerTool(Name = "get_tax_summary", ReadOnly = true, Idempotent = true, OpenWorld = false, Title = "Investment summary for the IRS")]
    [Description("What was sold and received in a year in the investment accounts, arranged as Portugal's IRS asks for it (oldest purchase " +
                 "sold first). It helps to organize the data: it is not an official document nor tax advice, and it leaves out crypto, " +
                 "interest and brokers not in euros. Always say so, and tell the person about the warnings. The person corrects countries " +
                 "and codes, and downloads the Excel file, in the app.")]
    public Task<string> TaxSummaryAsync(
        [Description(AccountIdText)] string account_id,
        [Description("Year of the sales; without it, the latest one that has any.")] int? year = null,
        CancellationToken cancellationToken = default)
        => ReadAsync<TaxSummary>(account_id, PlanningModule.Assets, "tax-summary" + Query(("year", year)), summary => new
        {
            summary.Year,
            yearsWithData = summary.Years,
            official = false,
            brokers = summary.Brokers.Select(b => new
            {
                b.Name, b.Currency, b.Country, b.CountryNumber,
                leftOutBecauseNotInEuros = !b.Supported,
                alsoPaidInterest = b.HasInterest,
                totals = new
                {
                    sales = b.Sales.Sum(s => s.SaleValue),
                    knownGain = b.Sales.Sum(s => s.Gain ?? 0m),
                    salesWithoutGain = b.Sales.Count(s => s.Gain is null),
                    dividendsNet = b.Dividends.Sum(d => d.Net),
                    foreignTax = b.Dividends.Sum(d => d.ForeignTax ?? 0m),
                    dividendsWithWarnings = b.Dividends.Count(d => d.Warnings.Count > 0),
                },
                truncated = b.Sales.Count > MaxRows || b.Dividends.Count > MaxRows,
                sales = b.Sales.Take(MaxRows),
                dividends = b.Dividends.Take(MaxRows),
            }),
        }, cancellationToken);

    [McpServerTool(Name = "list_assets", ReadOnly = true, Idempotent = true, OpenWorld = false, Title = "List assets")]
    [Description("What the family owns or looks after: houses, vehicles, people, pets, investments. Value, debt and what was spent on each " +
                 "one this year. People and pets have no value.")]
    public Task<string> ListAssetsAsync(
        [Description(AccountIdText)] string account_id,
        [Description("Also the archived ones.")] bool include_archived = false,
        CancellationToken cancellationToken = default)
        => ReadAsync<AssetList>(account_id, PlanningModule.Assets, "assets" + Query(("includeArchived", include_archived ? "true" : null)), list => new
        {
            totals = new { gross = list.TotalGross, debt = list.TotalDebt, net = list.TotalNet },
            items = list.Items.Select(AssetView),
        }, cancellationToken);

    [McpServerTool(Name = "list_projects", ReadOnly = true, Idempotent = true, OpenWorld = false, Title = "List projects and goals")]
    [Description("The projects (a trip, a renovation) and the goals (saving, paying off a debt): target, progress, deadline and, for the " +
                 "ones with tasks, what is paid, still to pay, saved and missing.")]
    public async Task<string> ListProjectsAsync(
        [Description(AccountIdText)] string account_id,
        [Description("Also the completed ones.")] bool include_completed = false,
        CancellationToken cancellationToken = default)
    {
        var allowed = await access.PlanningAsync(account_id, false, cancellationToken);
        if (allowed.Id is not { } id)
        {
            return allowed.Error!;
        }

        var goals = modules.GetAsync<GoalList>(PlanningModule.Goals, id.Value,
            "goals" + Query(("includeCompleted", include_completed ? "true" : "false")), cancellationToken);
        var plans = modules.GetAsync<List<PlanSummary>>(PlanningModule.Tasks, id.Value,
            "plan/summaries" + Query(("subjectType", PlanningWords.ProjectSubject)), cancellationToken);
        if (await goals is not { Status: PlanningCallStatus.Ok, Data: { } list })
        {
            return Failed(await goals);
        }

        var costs = await plans;
        var byProject = (costs.Data ?? []).ToDictionary(p => p.SubjectId);
        return McpAccess.Answer(new
        {
            active = list.ActiveCount,
            completed = list.CompletedCount,
            costsAvailable = costs.Status == PlanningCallStatus.Ok,
            items = list.Items.Select(g => new { project = ProjectView(g), costs = PlanView(byProject.GetValueOrDefault(g.Id)) }),
        });
    }

    [McpServerTool(Name = "get_project", ReadOnly = true, Idempotent = true, OpenWorld = false, Title = "Project detail")]
    [Description("One project or goal and its realized movements, newest first, up to 200. Its tasks come from list_tasks with project_id.")]
    public async Task<string> GetProjectAsync(
        [Description(AccountIdText)] string account_id,
        [Description("Id from list_projects.")] string project_id,
        CancellationToken cancellationToken)
        => Guid.TryParse(project_id, out var project)
            ? await ReadAsync<GoalDetail>(account_id, PlanningModule.Goals, $"goals/{project}", detail => new
            {
                project = ProjectView(detail.Goal),
                truncated = detail.Movements.Count > MaxRows,
                movements = detail.Movements.OrderByDescending(m => m.Date).Take(MaxRows),
            }, cancellationToken)
            : McpAccess.Error("not_found");

    [McpServerTool(Name = "create_task", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, Title = "Create a task")]
    [Description("Creates a task. Confirm it with the person first. With expected_amount and subcategory_id it also creates the planned " +
                 "movement of that cost, with the account's first payment method. With remind_at it reminds the person who allowed this " +
                 "connection, in the app's bell and by push where they turned it on. Not idempotent: never repeat a call that did not " +
                 "answer without checking list_tasks.")]
    public async Task<string> CreateTaskAsync(
        [Description(AccountIdText)] string account_id,
        [Description("What has to be done, short.")] string title,
        [Description(DateText)] string? due_date = null,
        [Description("Details.")] string? note = null,
        [Description("What it should cost.")] decimal? expected_amount = null,
        [Description("Expense subcategory of that cost, from list_categories.")] string? subcategory_id = null,
        [Description("none (default), monthly or yearly. It needs due_date.")] string repeat = "none",
        [Description("Last date of the repetition, yyyy-MM-dd.")] string? repeat_until = null,
        [Description("The asset it is about, from list_assets.")] string? asset_id = null,
        [Description("The project it is about, from list_projects. Not together with asset_id.")] string? project_id = null,
        [Description("Time of the reminder in the person's time zone, HH:mm. It needs due_date and time_zone.")] string? remind_at = null,
        [Description("How many days before due_date to remind, 0 (the same day, the default) to 60.")] int remind_days_before = 0,
        [Description("The person's time zone (IANA), e.g. Europe/Lisbon. Ask when you do not know it.")] string? time_zone = null,
        [Description("Text of the reminder, up to 200 characters; without it, the title.")] string? remind_text = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryDay(due_date, out var due) || !TryDay(repeat_until, out var until))
        {
            return McpAccess.Error("invalid_date");
        }

        if (!TryId(subcategory_id, out var subCategory) || !TryId(asset_id, out var asset) || !TryId(project_id, out var project)
            || (asset is not null && project is not null)
            || PlanningWords.Number(PlanningWords.TaskRepeats, repeat) is not { } every || (every != 0 && due is null))
        {
            return McpAccess.Error("invalid_arguments");
        }

        if ((expected_amount is null) != (subCategory is null))
        {
            return McpAccess.Error("amount_and_subcategory_go_together");
        }

        if (!TryReminder(remind_at, remind_days_before, time_zone, remind_text, due, out var reminder))
        {
            return McpAccess.Error("invalid_reminder");
        }

        return await ChangeAsync<TaskItem>(account_id, PlanningModule.Tasks, "tasks", new
        {
            title,
            note,
            dueDate = due,
            assetId = asset,
            goalId = project,
            expectedAmount = expected_amount,
            expectedSubCategoryId = subCategory,
            repeat = every,
            repeatUntil = until,
            reminder,
        }, task => new
        {
            task = TaskView(task),
            // a moment that has passed is not sent late
            reminderWarning = reminder is not null && task.RemindAtUtc is null ? "That moment has passed: no reminder will be sent." : null,
        }, cancellationToken);
    }

    [McpServerTool(Name = "complete_task", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false, Title = "Complete a task")]
    [Description("Marks a task as done. Confirm it with the person first. A task with a cost is paid: its movement becomes realized, with " +
                 "the expected amount and today's date unless amount and paid_on say otherwise. A repeating task that is paid gets its " +
                 "next one. The person undoes it in the app.")]
    public async Task<string> CompleteTaskAsync(
        [Description(AccountIdText)] string account_id,
        [Description("Task id from list_tasks.")] string task_id,
        [Description("What was really paid. Only for a task with a cost, together with paid_on.")] decimal? amount = null,
        [Description("When it was paid, yyyy-MM-dd. Together with amount.")] string? paid_on = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryDay(paid_on, out var day))
        {
            return McpAccess.Error("invalid_date");
        }

        if (!Guid.TryParse(task_id, out var task) || amount is <= 0)
        {
            return McpAccess.Error("invalid_arguments");
        }

        if ((amount is null) != (day is null))
        {
            return McpAccess.Error("amount_and_paid_on_go_together");
        }

        return amount is null
            ? await ChangeAsync<TaskItem>(account_id, PlanningModule.Tasks, $"tasks/{task}/complete", null,
                done => new { task = TaskView(done) }, cancellationToken)
            : await ChangeAsync<PaidTask>(account_id, PlanningModule.Tasks, $"tasks/{task}/pay", new { amount, date = day },
                paid => new { task = TaskView(paid.Task), next = paid.NextTask is { } next ? TaskView(next) : null }, cancellationToken);
    }

    [McpServerTool(Name = "create_asset", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false, Title = "Create an asset")]
    [Description("Adds something the family owns or looks after. Confirm it with the person first. Debts, photos and documents are added in " +
                 "the app. Not idempotent: never repeat a call that did not answer without checking list_assets.")]
    public async Task<string> CreateAssetAsync(
        [Description(AccountIdText)] string account_id,
        [Description("Name.")] string name,
        [Description("investment, real_estate, vehicle, business, other, person or pet.")] string type,
        [Description("What it is worth now, in the account's currency. Leave it out for a person or a pet.")] decimal? value = null,
        [Description("The date of that value, yyyy-MM-dd; without it, today.")] string? value_date = null,
        [Description("What it cost.")] decimal? purchase_value = null,
        [Description(DateText)] string? purchase_date = null,
        [Description("Bank or broker, for an investment.")] string? institution = null,
        [Description("Notes.")] string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryDay(value_date, out var valueDay) || !TryDay(purchase_date, out var purchaseDay))
        {
            return McpAccess.Error("invalid_date");
        }

        if (PlanningWords.Number(PlanningWords.AssetTypes, type) is not { } number)
        {
            return McpAccess.Error("invalid_type");
        }

        var worthless = number is 6 or 7;
        if (value is null != worthless)
        {
            return McpAccess.Error(worthless ? "people_and_pets_have_no_value" : "value_is_missing");
        }

        return await ChangeAsync<AssetItem>(account_id, PlanningModule.Assets, "assets", new
        {
            name,
            type = number,
            currentValue = value ?? 0m,
            valueDate = valueDay ?? DateOnly.FromDateTime(DateTime.UtcNow),
            // an investment can be sold in a day; the rest cannot be sold quickly
            liquidity = number == PlanningWords.Investment ? 1 : 4,
            institution,
            purchaseValue = purchase_value,
            purchaseDate = purchaseDay,
            hasDebt = false,
            notes,
        }, asset => new { asset = AssetView(asset) }, cancellationToken);
    }

    [McpServerTool(Name = "update_asset_value", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false,
        Title = "Update what an asset is worth")]
    [Description("Records what an asset is worth on a date. Confirm it with the person first. For an investment it is the new balance: the " +
                 "difference is recorded as a gain or a loss, so never use it for money put in or taken out, which is a transfer made in the app.")]
    public async Task<string> UpdateAssetValueAsync(
        [Description(AccountIdText)] string account_id,
        [Description("Id from list_assets or list_investments.")] string asset_id,
        [Description("The new value, zero or more, in the currency of the asset.")] decimal value,
        [Description("The date of that value, yyyy-MM-dd; without it, today.")] string? date = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryDay(date, out var given))
        {
            return McpAccess.Error("invalid_date");
        }

        if (!Guid.TryParse(asset_id, out var asset) || value < 0)
        {
            return McpAccess.Error("invalid_arguments");
        }

        var allowed = await access.PlanningAsync(account_id, true, cancellationToken);
        if (allowed.Id is not { } id)
        {
            return allowed.Error!;
        }

        var found = await modules.GetAsync<AssetItem>(PlanningModule.Assets, id.Value, $"assets/{asset}", cancellationToken);
        if (found is not { Status: PlanningCallStatus.Ok, Data: { } current })
        {
            return Failed(found);
        }

        var day = given ?? DateOnly.FromDateTime(DateTime.UtcNow);
        return current.Type == PlanningWords.Investment
            ? await ChangeAsync<BrokerItem>(account_id, PlanningModule.Assets, $"brokers/{asset}/balance", new { newBalance = value, date = day },
                broker => new { investment = InvestmentView(broker) }, cancellationToken)
            : await ChangeAsync<AssetItem>(account_id, PlanningModule.Assets, $"assets/{asset}/valuations", new { date = day, value },
                updated => new { asset = AssetView(updated) }, cancellationToken);
    }

    [McpServerTool(Name = "create_project", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false,
        Title = "Create a project or goal")]
    [Description("Creates a project (a trip, a renovation) or a goal. Confirm it with the person first; then add its costs with create_task " +
                 "and project_id. Not idempotent: never repeat a call that did not answer without checking list_projects.")]
    public async Task<string> CreateProjectAsync(
        [Description(AccountIdText)] string account_id,
        [Description("Name.")] string name,
        [Description("project (default), save or pay_off_debt.")] string kind = "project",
        [Description("Budget of the project (may be 0) or amount of the goal.")] decimal target_amount = 0m,
        [Description(DateText)] string? start_date = null,
        [Description("The date to finish it, yyyy-MM-dd.")] string? deadline = null,
        [Description("The asset it is about, from list_assets.")] string? about_asset_id = null,
        [Description("How many people take part.")] int? people = null,
        [Description("Notes.")] string? notes = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryDay(start_date, out var start) || !TryDay(deadline, out var end))
        {
            return McpAccess.Error("invalid_date");
        }

        if (PlanningWords.Number(PlanningWords.GoalKinds, kind) is not { } number || !TryId(about_asset_id, out var asset))
        {
            return McpAccess.Error("invalid_arguments");
        }

        return await ChangeAsync<GoalItem>(account_id, PlanningModule.Goals, "goals", new
        {
            name,
            kind = number,
            targetAmount = target_amount,
            startDate = start,
            deadline = end,
            aboutAssetId = asset,
            people,
            notes,
        }, goal => new { project = ProjectView(goal) }, cancellationToken);
    }

    private async Task<string> ReadAsync<T>(string accountId, PlanningModule module, string path, Func<T, object> view,
        CancellationToken cancellationToken)
    {
        var allowed = await access.PlanningAsync(accountId, false, cancellationToken);
        if (allowed.Id is not { } id)
        {
            return allowed.Error!;
        }

        var answer = await modules.GetAsync<T>(module, id.Value, path, cancellationToken);
        return answer is { Status: PlanningCallStatus.Ok, Data: { } data } ? McpAccess.Answer(view(data)) : Failed(answer);
    }

    private async Task<string> ChangeAsync<T>(string accountId, PlanningModule module, string path, object? body, Func<T, object> view,
        CancellationToken cancellationToken)
    {
        var allowed = await access.PlanningAsync(accountId, true, cancellationToken);
        if (allowed.Id is not { } id)
        {
            return allowed.Error!;
        }

        var answer = await modules.PostAsync<T>(module, id.Value, path, body, cancellationToken);
        return answer switch
        {
            { Status: PlanningCallStatus.Ok, Data: { } data } => McpAccess.Answer(new { ok = true, saved = view(data), warnings = answer.Warnings }),
            { Status: PlanningCallStatus.Ok or PlanningCallStatus.Unavailable } => McpAccess.Answer(new { error = "no_answer", what_to_do = Unknown }),
            _ => Failed(answer),
        };
    }

    private static string Failed<T>(PlanningAnswer<T> answer) => answer.Status switch
    {
        PlanningCallStatus.NoAccess => McpAccess.NoAccess,
        PlanningCallStatus.NotFound => McpAccess.Error("not_found"),
        PlanningCallStatus.Refused => McpAccess.Refused(answer.Errors),
        _ => McpAccess.Error("temporarily_unavailable"),
    };

    private static object TaskView(TaskItem t) => new
    {
        t.Id, t.Title, t.Note, t.DueDate,
        status = PlanningWords.Of(PlanningWords.Buckets, t.Bucket),
        repeat = PlanningWords.Of(PlanningWords.TaskRepeats, t.Repeat),
        t.RepeatUntil, t.ExpectedAmount, subcategoryId = t.ExpectedSubCategoryId, movementId = t.ExpectedMovementId, movement = t.MovementState,
        t.PaidAmount, t.PaidOn, t.AssetId, projectId = t.GoalId,
        reminder = t.Reminder is { } r ? new { r.DaysBefore, r.Time, r.TimeZone, r.Text, nextAtUtc = t.RemindAtUtc } : null,
    };

    private static object AssetView(AssetItem a) => new
    {
        a.Id, a.Name, type = PlanningWords.Of(PlanningWords.AssetTypes, a.Type), a.Subtype, a.Institution, a.Currency,
        value = a.EstimatedValue, informedValue = a.CurrentValue, a.ValueDate, a.NetValue, debt = a.EffectiveDebtBalance, a.DebtMonthlyPayment,
        a.DebtEndDate, a.PurchaseValue, a.PurchaseDate, spentThisYear = a.YearExpenses, investedThisYear = a.YearContributions, a.Archived,
    };

    private static object InvestmentView(BrokerItem b) => new
    {
        b.Id, b.Name, b.Institution, b.Currency, balance = b.CurrentBalance, invested = b.InvestedTotal, yield = b.YieldTotal, b.YieldPercent,
        lastUpdated = b.LastUpdatedDate,
        parts = (b.Parts ?? []).Select(p => new
        {
            p.Name, kind = PlanningWords.Of(PlanningWords.PartKinds, p.Kind), p.Value, p.SharePercent,
            assetId = p.SubjectType == PlanningWords.ProjectSubject ? null : p.SubjectId,
            projectId = p.SubjectType == PlanningWords.ProjectSubject ? p.SubjectId : null,
            targets = p.Targets,
        }),
    };

    private static object ProjectView(GoalItem g) => new
    {
        g.Id, g.Name, kind = PlanningWords.Of(PlanningWords.GoalKinds, g.Kind), target = g.TargetAmount, g.StartDate, g.Deadline,
        progress = g.ProgressAvailable
            ? new { accumulated = g.CurrentAmount, percent = g.ProgressPercent, g.MonthlyNeeded, pace = PlanningWords.Of(PlanningWords.Paces, g.PaceStatus), g.ProjectedDate }
            : null,
        g.AboutAssetId, g.People, g.Notes, g.CompletedAt,
    };

    private static object? PlanView(PlanSummary? p) => p is null ? null : new
    {
        p.Total, p.Paid, p.ToPay, saved = p.Saved.OnAccount + p.Saved.LinkedParts, p.Missing, p.TasksDone, p.TasksTotal, p.Status,
    };

    /// <summary>No time means no reminder; the other fields alone are a mistake, not something to ignore.</summary>
    private static bool TryReminder(string? time, int daysBefore, string? timeZone, string? text, DateOnly? due, out TaskReminderItem? reminder)
    {
        reminder = null;
        if (string.IsNullOrWhiteSpace(time))
        {
            return daysBefore == 0 && string.IsNullOrWhiteSpace(text);
        }

        if (due is null || string.IsNullOrWhiteSpace(timeZone)
                        || !TimeOnly.TryParseExact(time.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
        {
            return false;
        }

        reminder = new TaskReminderItem(daysBefore, at, timeZone.Trim(), text);
        return true;
    }

    private static bool TryDay(string? text, out DateOnly? day)
    {
        day = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var valid = DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed);
        day = valid ? parsed : null;
        return valid;
    }

    private static bool TryId(string? text, out Guid? id)
    {
        id = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var valid = Guid.TryParse(text, out var parsed);
        id = valid ? parsed : null;
        return valid;
    }

    private static string Query(params (string Name, object? Value)[] values)
    {
        var given = values.Where(v => v.Value is not null).Select(v => $"{v.Name}={Uri.EscapeDataString(v.Value!.ToString()!)}").ToList();
        return given.Count == 0 ? string.Empty : "?" + string.Join('&', given);
    }
}
