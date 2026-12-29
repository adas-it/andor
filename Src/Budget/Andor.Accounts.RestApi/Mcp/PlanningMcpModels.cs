namespace Andor.Accounts.RestApi.Mcp;

// What the tools read from Tasks, Assets and Goals: only the fields they use, as this service's own types (ADR-0006).

internal sealed record TaskItem(Guid Id, string Title, string? Note, DateOnly? DueDate, DateTime? DoneAt, int Bucket, Guid? AssetId, Guid? GoalId,
    decimal? ExpectedAmount, Guid? ExpectedSubCategoryId, Guid? ExpectedMovementId, int Repeat, DateOnly? RepeatUntil, Guid? ResponsibleUserId,
    decimal? PaidAmount, DateOnly? PaidOn, string? MovementState, TaskReminderItem? Reminder = null, DateTime? RemindAtUtc = null);

internal sealed record TaskReminderItem(int DaysBefore, TimeOnly Time, string TimeZone, string? Text);

internal sealed record TaskList(int OverdueCount, int Next30DaysCount, int LaterCount, int DoneCount, int? PlanLimit, IReadOnlyList<TaskItem> Items);

internal sealed record PaidTask(TaskItem Task, TaskItem? NextTask);

internal sealed record PlanSaved(decimal OnAccount, decimal LinkedParts);

internal sealed record PlanSummary(Guid SubjectId, decimal ToPay, decimal Paid, decimal Total, PlanSaved Saved, decimal Missing, int TasksDone,
    int TasksTotal, string Status);

internal sealed record AssetItem(Guid Id, string Name, int Type, string? Subtype, decimal CurrentValue, DateOnly ValueDate, decimal EstimatedValue,
    decimal NetValue, decimal YearExpenses, decimal YearContributions, string? Institution, decimal? PurchaseValue, DateOnly? PurchaseDate,
    decimal? EffectiveDebtBalance, decimal? DebtMonthlyPayment, DateOnly? DebtEndDate, string? Currency, bool Archived);

internal sealed record AssetList(decimal TotalGross, decimal TotalDebt, decimal TotalNet, IReadOnlyList<AssetItem> Items);

internal sealed record BrokerPart(string Name, decimal Value, decimal SharePercent, int Kind, int? SubjectType, Guid? SubjectId,
    IReadOnlyList<BrokerTarget>? Targets);

internal sealed record BrokerTarget(string Label, decimal TargetPercent, decimal CurrentPercent);

internal sealed record HoldingItem(string Ticker, string Name, string ClassKey, decimal Price, DateOnly? PriceDate, decimal Quantity,
    decimal AveragePrice, decimal CurrentValue, bool Oversold, string? Isin, decimal RealizedResult);

internal sealed record BrokerItem(Guid Id, string Name, string? Institution, string Currency, decimal CurrentBalance, decimal InvestedTotal,
    decimal YieldTotal, decimal YieldPercent, DateOnly LastUpdatedDate, IReadOnlyList<BrokerPart>? Parts, IReadOnlyList<HoldingItem>? Holdings);

internal sealed record BrokerYear(int Year, decimal SalesResult, decimal Dividends, decimal Interest, decimal Fees, decimal Deposits, decimal Withdrawals);

internal sealed record BrokerResults(IReadOnlyList<BrokerYear> Years);

internal sealed record TaxSale(string Ticker, string Name, string? Isin, string? Country, int? CountryNumber, string Code, bool Domestic,
    decimal Quantity, DateOnly SaleDate, decimal SaleValue, DateOnly? PurchaseDate, decimal? PurchaseValue, decimal Expenses, decimal? Gain,
    IReadOnlyList<string> Warnings);

internal sealed record TaxDividend(DateOnly Date, string Ticker, string Name, string? Isin, string? Country, int? CountryNumber, string Code,
    bool Domestic, decimal Net, decimal? Gross, decimal? ForeignTax, string? TaxNote, decimal? PortugueseTax, IReadOnlyList<string> Warnings);

internal sealed record TaxBroker(string Name, string Currency, string? Country, int? CountryNumber, bool Supported, bool HasInterest,
    IReadOnlyList<TaxSale> Sales, IReadOnlyList<TaxDividend> Dividends);

internal sealed record TaxSummary(int Year, IReadOnlyList<int> Years, IReadOnlyList<TaxBroker> Brokers);

internal sealed record GoalItem(Guid Id, string Name, int Kind, decimal TargetAmount, decimal CurrentAmount, decimal ProgressPercent,
    decimal MonthlyNeeded, int PaceStatus, DateOnly? StartDate, DateOnly? Deadline, DateOnly? ProjectedDate, Guid? AboutAssetId, string? Notes,
    DateTime? CompletedAt, bool ProgressAvailable, int? People);

internal sealed record GoalList(int ActiveCount, int CompletedCount, decimal TotalTarget, decimal TotalAccumulated, IReadOnlyList<GoalItem> Items);

internal sealed record GoalMovement(Guid Id, string Description, decimal Value, DateOnly Date, string SubCategoryName);

internal sealed record GoalDetail(GoalItem Goal, IReadOnlyList<GoalMovement> Movements);

/// <summary>The numbers of the other services as the words that the tools take and answer.</summary>
internal static class PlanningWords
{
    public const int Investment = 1;
    public const int ProjectSubject = 2;

    public static readonly IReadOnlyDictionary<int, string> Buckets = new Dictionary<int, string>
        { [1] = "overdue", [2] = "next_30_days", [3] = "later", [4] = "done" };

    public static readonly IReadOnlyDictionary<int, string> TaskRepeats = new Dictionary<int, string>
        { [0] = "none", [1] = "monthly", [2] = "yearly" };

    public static readonly IReadOnlyDictionary<int, string> AssetTypes = new Dictionary<int, string>
    {
        [Investment] = "investment", [2] = "real_estate", [3] = "vehicle", [4] = "business", [5] = "other", [6] = "person", [7] = "pet",
    };

    public static readonly IReadOnlyDictionary<int, string> GoalKinds = new Dictionary<int, string>
        { [1] = "save", [2] = "pay_off_debt", [3] = "project" };

    public static readonly IReadOnlyDictionary<int, string> Paces = new Dictionary<int, string>
        { [1] = "on_track", [2] = "almost", [3] = "behind", [4] = "completed" };

    public static readonly IReadOnlyDictionary<int, string> PartKinds = new Dictionary<int, string>
        { [1] = "reserved", [2] = "for_asset_or_project", [3] = "free" };

    /// <summary>A number that this service does not know yet is shown as it is.</summary>
    public static string Of(IReadOnlyDictionary<int, string> words, int number)
        => words.GetValueOrDefault(number) ?? number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static int? Number(IReadOnlyDictionary<int, string> words, string? word)
        => words.Where(w => string.Equals(w.Value, word?.Trim(), StringComparison.OrdinalIgnoreCase)).Select(w => (int?)w.Key).FirstOrDefault();
}
