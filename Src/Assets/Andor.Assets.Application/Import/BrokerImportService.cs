using System.Text;
using System.Text.RegularExpressions;
using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.Application.Import;

public interface IBrokerImportService
{
    Task<ApplicationResult<BrokerTemplateFile?>> TemplateAsync(Guid accountId, Guid brokerId, string? lang, string? format, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerImportPreviewOutput?>> PreviewAsync(Guid accountId, Guid brokerId, IReadOnlyList<BrokerFile> files, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerImportOutput?>> ConfirmAsync(Guid accountId, Guid brokerId, ConfirmBrokerImportInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<object?>> UndoAsync(Guid accountId, Guid brokerId, Guid importId, CancellationToken cancellationToken);
    Task<ApplicationResult<object?>> DeleteActivityAsync(Guid accountId, Guid brokerId, Guid activityId, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerResultsOutput?>> ResultsAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken);
}

/// <summary>
/// "Importar arquivo" of a broker: any file becomes rows of the Lemven template, the person reviews them, and only then they are
/// saved. A filled template is read by code. There is no reader for any broker in particular: the AI says how the columns of
/// its file fit the template, so a broker that changes its export needs no change here.
/// </summary>
public sealed partial class BrokerImportService(
    IBrokerImportRepository imports,
    IHoldingRepository holdings,
    IBrokerRepository brokers,
    IAccountsGateway accounts,
    IAiAllowanceGateway allowance,
    IBrokerTableReader tables,
    IBrokerTemplateWriter templates,
    IBrokerFileAi ai,
    ISecurityRepository securities,
    TimeProvider clock) : IBrokerImportService
{
    private static readonly HashSet<string> DocumentTypes =
        new(StringComparer.OrdinalIgnoreCase) { "application/pdf", "image/jpeg", "image/png", "image/webp" };

    [GeneratedRegex(@"/Type\s*/Page(?![a-zA-Z])")]
    private static partial Regex PdfPage();

    public async Task<ApplicationResult<BrokerTemplateFile?>> TemplateAsync(
        Guid accountId, Guid brokerId, string? lang, string? format, CancellationToken cancellationToken)
    {
        var (broker, currency, error) = await OpenAsync(accountId, brokerId, edit: true, cancellationToken);
        if (broker is null)
        {
            return Fail<BrokerTemplateFile>(error!);
        }

        var csv = string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase);
        return ApplicationResult<BrokerTemplateFile?>.Success(Data: templates.Write(BrokerTemplateTexts.For(lang), currency, csv ? "csv" : "xlsx"));
    }

    public async Task<ApplicationResult<BrokerImportPreviewOutput?>> PreviewAsync(
        Guid accountId, Guid brokerId, IReadOnlyList<BrokerFile> files, CancellationToken cancellationToken)
    {
        var (broker, currency, error) = await OpenAsync(accountId, brokerId, edit: true, cancellationToken);
        if (broker is null)
        {
            return Fail<BrokerImportPreviewOutput>(error!);
        }

        if (files.Count is 0 or > BrokerImportLimits.MaxFiles ||
            files.Any(f => f.Content.Length == 0 || f.Content.Length > BrokerImportLimits.MaxFileBytes))
        {
            return Fail<BrokerImportPreviewOutput>(FileInvalid(files.FirstOrDefault()?.Name));
        }

        var readings = new List<FileReading>();
        AiAllowance? balance = null;
        foreach (var file in files)
        {
            var (reading, used, problem) = await ReadAsync(accountId, file, currency, cancellationToken);
            if (reading is null)
            {
                return Fail<BrokerImportPreviewOutput>(problem!);
            }

            balance = used ?? balance;
            readings.Add(reading);
        }

        if (readings.Sum(r => r.Rows.Count) > BrokerImportLimits.MaxRows)
        {
            return Fail<BrokerImportPreviewOutput>(TooManyRows());
        }

        var saved = await holdings.ListByBrokerAsync(accountId, brokerId, cancellationToken);
        var activities = await imports.ListActivitiesAsync(accountId, brokerId, cancellationToken);
        var rows = Compare(readings, saved, activities, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        var (splits, incomplete, open) = Simulate(saved, rows.Where(r => r.Status == StatusNew && r.Errors.Count == 0).Select(r => r.Row));

        return ApplicationResult<BrokerImportPreviewOutput?>.Success(Data: new BrokerImportPreviewOutput(
            currency,
            files.Select((f, i) => new BrokerImportFileOutput(f.Name, readings[i].Source, readings[i].Rows.Count)).ToList(),
            rows,
            readings.SelectMany((r, i) => r.Skipped.Select(s => new BrokerImportSkippedRow(i, s.Line, s.Text))).ToList(),
            splits,
            incomplete,
            open,
            balance is null ? null : new BrokerImportAiUsage(balance.Used, balance.Limit)));
    }

    public const string StatusNew = "new";
    public const string StatusImported = "imported";
    public const string StatusSimilar = "similar";
    public const string StatusCompletes = "completes";

    private async Task<(FileReading? Reading, AiAllowance? Used, ErrorModel? Error)> ReadAsync(
        Guid accountId, BrokerFile file, string currency, CancellationToken cancellationToken)
    {
        var isDocument = DocumentTypes.Contains(file.ContentType);
        IReadOnlyList<TableRow>? table = null;
        if (!isDocument)
        {
            table = tables.Read(file);
            if (table is null)
            {
                return (null, null, FileInvalid(file.Name));
            }

            if (table.Count > BrokerImportLimits.MaxRows + 100)
            {
                return (null, null, TooManyRows());
            }

            if (TemplateRowsReader.TryRead(table) is { } known)
            {
                return (known, null, null);
            }
        }
        else if (string.Equals(file.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase) &&
                 PdfPage().Count(Encoding.Latin1.GetString(file.Content)) > BrokerImportLimits.MaxDocumentPages)
        {
            return (null, null, FileInvalid(file.Name));
        }

        if (!ai.IsConfigured)
        {
            return (null, null, new ErrorModel((int)AssetErrorCode.AiNotConfigured, "AI is not configured.", "ai"));
        }

        var balance = await allowance.GetAsync(accountId, cancellationToken);
        if (balance is null)
        {
            return (null, null, AiUnavailable());
        }

        if (!balance.CanImport)
        {
            return (null, null, new ErrorModel((int)AssetErrorCode.ImportAiQuota, "The AI quota of the plan is used up.", "ai"));
        }

        var (reading, status, use) = table is null
            ? await ReadDocumentAsync(file, currency, cancellationToken)
            : await ReadTableAsync(table, currency, cancellationToken);

        // like a statement: only a usable reading is charged
        var usable = status == AssetExtractionStatus.Ok && reading is { Rows.Count: > 0 };
        if (use is not null)
        {
            await allowance.RecordAsync(accountId, use, usable);
        }

        if (status != AssetExtractionStatus.Ok)
        {
            return (null, null, AiUnavailable());
        }

        return usable ? (reading, balance with { Used = balance.Used + 1 }, null) : (null, null, NotRecognized(file.Name));
    }

    private async Task<(FileReading?, AssetExtractionStatus, AiTokenUse?)> ReadDocumentAsync(
        BrokerFile file, string currency, CancellationToken cancellationToken)
    {
        var read = await ai.ReadDocumentAsync(file, currency, cancellationToken);
        return (read.Data is null ? null : MappedRowsReader.Read(read.Data, currency), read.Status, read.Use);
    }

    private async Task<(FileReading?, AssetExtractionStatus, AiTokenUse?)> ReadTableAsync(
        IReadOnlyList<TableRow> table, string currency, CancellationToken cancellationToken)
    {
        var mapped = await ai.MapColumnsAsync(TableSample.Of(table), currency, cancellationToken);
        var mapping = mapped.Data;
        return (mapping is { Date: not null } && (mapping.Kind ?? mapping.Quantity) is not null ? MappedRowsReader.Read(table, mapping, currency) : null, mapped.Status, mapped.Use);
    }

    /// <summary>What is already saved: by the key of the row or, from another source, by its content.</summary>
    private static List<BrokerImportPreviewRow> Compare(
        IReadOnlyList<FileReading> readings, IReadOnlyList<Holding> saved, IReadOnlyList<BrokerActivity> activities, DateOnly today)
    {
        var trades = saved.SelectMany(h => h.Trades.Select(t => (Holding: h, Trade: t))).ToList();
        var keys = trades.Select(t => t.Trade.ImportKey).OfType<string>().Concat(activities.Select(a => a.ImportKey))
            .ToHashSet(StringComparer.Ordinal);
        var incoming = readings.SelectMany(r => r.Rows).Select(r => r.Row.Key).ToHashSet(StringComparer.Ordinal);

        // a record that this file repeats by key is not also "similar" to another of its rows
        var contents = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var content in trades.Where(t => t.Trade.ImportKey is not { } k || !incoming.Contains(k)).Select(t => Content(t.Holding.Ticker, t.Trade))
                     .Concat(activities.Where(a => !incoming.Contains(a.ImportKey)).Select(Content)))
        {
            contents[content] = contents.GetValueOrDefault(content) + 1;
        }

        var byKey = activities.ToDictionary(a => a.ImportKey, StringComparer.Ordinal);
        var byContent = activities.Where(a => !incoming.Contains(a.ImportKey)).ToLookup(Content, StringComparer.Ordinal);
        var completed = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<BrokerImportPreviewRow>();
        for (var i = 0; i < readings.Count; i++)
        {
            foreach (var read in readings[i].Rows)
            {
                if (!seen.Add(read.Row.Key))
                {
                    continue; // two files that cover the same days
                }

                var row = read.Row;
                var status = StatusNew;
                if (keys.Contains(row.Key))
                {
                    status = byKey.TryGetValue(row.Key, out var same) && CanComplete(same, row) ? StatusCompletes : StatusImported;
                }
                else if (Content(row) is { } content && contents.GetValueOrDefault(content) > 0)
                {
                    contents[content]--;
                    status = StatusSimilar;
                    if (byContent[content].FirstOrDefault(a => CanComplete(a, row) && !completed.Contains(a.ImportKey)) is { } known)
                    {
                        // the same dividend, read from another file: the row takes the identity of the saved one
                        _ = completed.Add(known.ImportKey);
                        row = row with { Key = known.ImportKey };
                        status = StatusCompletes;
                    }
                }

                rows.Add(new BrokerImportPreviewRow(i, read.Line, row, status,
                    [.. read.Errors, .. BrokerRowValidator.Check(row, today)]));
            }
        }

        return rows;
    }

    private static bool CanComplete(BrokerActivity saved, BrokerImportRow row)
        => row.Kind == BrokerRowKinds.Dividend && saved.CanFill(row.Gross, row.Tax, row.TaxNote);

    private static string Content(string ticker, HoldingTrade trade)
        => FormattableString.Invariant($"{(int)trade.Kind}|{trade.Date:yyyy-MM-dd}|{ticker}|{trade.Quantity:0.0000}");

    private static string Content(BrokerActivity activity)
        => FormattableString.Invariant($"a{(int)activity.Kind}|{activity.Date:yyyy-MM-dd}|{activity.Ticker}|{activity.Amount:0.00}");

    private static string? Content(BrokerImportRow row)
    {
        if (row.Date is not { } date)
        {
            return null;
        }

        return BrokerRowKinds.IsTrade(row.Kind)
            ? FormattableString.Invariant($"{(int)BrokerRowKinds.TradeKind(row.Kind)}|{date:yyyy-MM-dd}|{row.Ticker}|{row.Quantity ?? 0m:0.0000}")
            : FormattableString.Invariant(
                $"a{(int)BrokerRowKinds.ActivityKind(row.Kind)}|{date:yyyy-MM-dd}|{row.Ticker}|{BrokerRowKinds.SignedAmount(row.Kind, row.Total ?? 0m):0.00}");
    }

    /// <summary>
    /// How the assets end up. A sale of exactly n times the shares held (2 held, 20 sold) means a split that the
    /// file leaves out: it is suggested, never applied alone.
    /// </summary>
    private static (List<BrokerImportSplitSuggestion> Splits, List<string> Incomplete, List<BrokerImportPosition> Open) Simulate(
        IReadOnlyList<Holding> saved, IEnumerable<BrokerImportRow> rows)
    {
        var splits = new List<BrokerImportSplitSuggestion>();
        var incomplete = new List<string>();
        var open = new List<BrokerImportPosition>();
        var trades = saved.ToDictionary(h => h.Id, h => h.Trades.ToList());
        var groups = saved.Select(h => new HoldingGroup(h.Ticker, h.Name, h.Isin, h.Id)).ToList();
        foreach (var row in rows.Where(r => BrokerRowKinds.IsTrade(r.Kind)))
        {
            var group = HoldingGroup.Match(groups, row);
            if (!trades.TryGetValue(group.HoldingId, out var list))
            {
                trades[group.HoldingId] = list = [];
            }

            if (ToTrade(row, group.HoldingId, Guid.Empty, Guid.Empty, DateTime.UnixEpoch) is { } trade)
            {
                list.Add(trade);
            }
        }

        foreach (var group in groups)
        {
            var quantity = 0m;
            var missing = false;
            foreach (var trade in Holding.InOrder(trades[group.HoldingId]))
            {
                if (trade.Kind == HoldingTradeKind.Buy)
                {
                    quantity += trade.Quantity;
                }
                else if (trade.Kind == HoldingTradeKind.Split)
                {
                    quantity = quantity > 0m ? trade.Quantity : 0m;
                }
                else
                {
                    if (trade.Quantity > quantity + Holding.QuantityTolerance)
                    {
                        if (SplitRatio(quantity, trade.Quantity) is { } ratio)
                        {
                            splits.Add(new BrokerImportSplitSuggestion(
                                new BrokerImportRow($"split:{group.Isin ?? group.Ticker}:{trade.Date:yyyyMMdd}", BrokerRowKinds.Split, trade.Date,
                                    trade.ExecutedAt, group.Ticker, group.Name, group.Isin, trade.Quantity),
                                quantity, ratio));
                            quantity = trade.Quantity;
                        }
                        else
                        {
                            missing = true;
                            quantity = trade.Quantity;
                        }
                    }

                    quantity -= trade.Quantity;
                }
            }

            if (missing)
            {
                incomplete.Add(group.Ticker);
            }

            if (quantity > Holding.QuantityTolerance)
            {
                open.Add(new BrokerImportPosition(group.Ticker, group.Name, decimal.Round(quantity, HoldingTrade.QuantityDecimals)));
            }
        }

        return (splits, incomplete, open.OrderBy(o => o.Ticker, StringComparer.Ordinal).ToList());
    }

    private static int? SplitRatio(decimal held, decimal sold)
    {
        if (held <= 0m)
        {
            return null;
        }

        var ratio = sold / held;
        var whole = decimal.Round(ratio, 0);
        return whole is >= 2m and <= 100m && Math.Abs(ratio - whole) <= 0.0001m ? (int)whole : null;
    }

    public async Task<ApplicationResult<BrokerImportOutput?>> ConfirmAsync(
        Guid accountId, Guid brokerId, ConfirmBrokerImportInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var (broker, _, error) = await OpenAsync(accountId, brokerId, edit: true, cancellationToken);
        if (broker is null)
        {
            return Fail<BrokerImportOutput>(error!);
        }

        if (await imports.GetImportAsync(accountId, brokerId, input.ImportId, cancellationToken) is { } done)
        {
            return ApplicationResult<BrokerImportOutput?>.Success(Data: ToOutput(done));
        }

        var rows = input.Rows ?? [];
        if (rows.Count > BrokerImportLimits.MaxRows)
        {
            return Fail<BrokerImportOutput>(TooManyRows());
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        for (var i = 0; i < rows.Count; i++)
        {
            var problems = BrokerRowValidator.Check(rows[i], today);
            if (string.IsNullOrWhiteSpace(rows[i].Key) || rows[i].Key.Length > HoldingTrade.MaxImportKeyLength)
            {
                problems.Add("key");
            }

            if (problems.Count > 0)
            {
                return Fail<BrokerImportOutput>(new ErrorModel((int)AssetErrorCode.InvalidImport, $"Row {i + 1}: check {string.Join(", ", problems)}.", "rows"));
            }
        }

        var saved = await holdings.ListByBrokerAsync(accountId, brokerId, cancellationToken);
        var existingActivities = await imports.ListActivitiesToEditAsync(accountId, brokerId, cancellationToken);
        var known = saved.SelectMany(h => h.Trades).Select(t => t.ImportKey).OfType<string>()
            .Concat(existingActivities.Select(a => a.ImportKey))
            .ToHashSet(StringComparer.Ordinal);
        var fresh = rows.Where(r => known.Add(r.Key)).ToList();
        var existingByKey = existingActivities.ToDictionary(a => a.ImportKey, StringComparer.Ordinal);
        var completed = rows.Count(r => r.Kind == BrokerRowKinds.Dividend && existingByKey.TryGetValue(r.Key, out var dividend) &&
                                        dividend.FillTax(r.Gross, r.Tax, r.TaxNote, r.Isin));
        if (fresh.Count == 0 && completed > 0)
        {
            // nothing to undo later, so there is no import to keep
            var names = string.Join(", ", input.FileNames ?? []);
            return await imports.TrySaveAsync(cancellationToken)
                ? ApplicationResult<BrokerImportOutput?>.Success(Data: new BrokerImportOutput(input.ImportId, names, 0, 0, now, completed))
                : Fail<BrokerImportOutput>(SavedByAnother());
        }

        if (fresh.Count == 0)
        {
            return Fail<BrokerImportOutput>(new ErrorModel((int)AssetErrorCode.ImportNothingNew, "Everything in this file is already saved.", "rows"));
        }

        var groups = saved.Select(h => new HoldingGroup(h.Ticker, h.Name, h.Isin, h.Id)).ToList();
        var created = new Dictionary<Guid, Holding>();
        var trades = new List<HoldingTrade>();
        var activities = new List<BrokerActivity>();
        foreach (var row in fresh)
        {
            if (!BrokerRowKinds.IsTrade(row.Kind))
            {
                var (result, activity) = BrokerActivity.Create(
                    brokerId, accountId, input.ImportId, BrokerRowKinds.ActivityKind(row.Kind), row.Date!.Value,
                    BrokerRowKinds.SignedAmount(row.Kind, row.Total!.Value), row.Ticker, row.Name, row.Key, now);
                if (result.IsFailure || activity is null)
                {
                    return FromDomain(result);
                }

                activity.SetIsin(row.Isin);
                _ = activity.FillTax(row.Gross, row.Tax, row.TaxNote, row.Isin);
                activities.Add(activity);
                continue;
            }

            var group = HoldingGroup.Match(groups, row);
            if (saved.FirstOrDefault(h => h.Id == group.HoldingId) is { } existing)
            {
                if (existing.Isin is null)
                {
                    existing.SetIsin(row.Isin, now);
                }
            }
            else if (!created.ContainsKey(group.HoldingId))
            {
                var (result, holding) = Holding.Create(
                    brokerId, accountId, null, row.Ticker!, Clip(row.Name) ?? row.Ticker!, HoldingClasses.Stocks, 0m, null, now);
                if (result.IsFailure || holding is null)
                {
                    return FromDomain(result);
                }

                holding.SetIsin(row.Isin, now);
                created[group.HoldingId] = holding;
            }

            var holdingId = created.TryGetValue(group.HoldingId, out var added) ? added.Id : group.HoldingId;
            if (ToTrade(row, holdingId, accountId, input.ImportId, now) is not { } trade)
            {
                return Fail<BrokerImportOutput>(new ErrorModel((int)AssetErrorCode.InvalidImport, $"Invalid trade of {row.Ticker}.", "rows"));
            }

            trades.Add(trade);
        }

        var (importResult, import) = BrokerImport.Create(
            input.ImportId, brokerId, accountId, input.FileNames ?? [], trades.Count, activities.Count, actorUserId, now);
        if (importResult.IsFailure || import is null)
        {
            return FromDomain(importResult);
        }

        await imports.AddAsync(import, created.Values.ToList(), trades, activities, cancellationToken);
        if (!await imports.TrySaveAsync(cancellationToken))
        {
            return Fail<BrokerImportOutput>(SavedByAnother());
        }

        await securities.AddMissingAsync(
            fresh.Select(r => Security.From(r.Isin, r.Ticker, r.Name, now)).OfType<Security>().DistinctBy(s => s.Isin).ToList(), cancellationToken);
        return ApplicationResult<BrokerImportOutput?>.Success(Data: ToOutput(import) with { CompletedCount = completed });
    }

    private static ErrorModel SavedByAnother()
        => new((int)AssetErrorCode.ConcurrencyConflict, "These rows were being saved by another request.", "rows");

    public async Task<ApplicationResult<object?>> UndoAsync(Guid accountId, Guid brokerId, Guid importId, CancellationToken cancellationToken)
    {
        var (broker, _, error) = await OpenAsync(accountId, brokerId, edit: true, cancellationToken);
        if (broker is null)
        {
            return Fail<object>(error!);
        }

        if (await imports.GetImportAsync(accountId, brokerId, importId, cancellationToken) is not { } import)
        {
            return Fail<object>(new ErrorModel((int)AssetErrorCode.AssetNotFound, "Import not found.", "importId"));
        }

        await imports.RemoveImportAsync(import, cancellationToken);
        return await SavedAsync(cancellationToken);
    }

    public async Task<ApplicationResult<object?>> DeleteActivityAsync(Guid accountId, Guid brokerId, Guid activityId, CancellationToken cancellationToken)
    {
        var (broker, _, error) = await OpenAsync(accountId, brokerId, edit: true, cancellationToken);
        if (broker is null)
        {
            return Fail<object>(error!);
        }

        if (await imports.GetActivityAsync(accountId, brokerId, activityId, cancellationToken) is not { } activity)
        {
            return Fail<object>(new ErrorModel((int)AssetErrorCode.AssetNotFound, "Activity not found.", "activityId"));
        }

        await imports.RemoveActivityAsync(activity, cancellationToken);
        return await SavedAsync(cancellationToken);
    }

    private async Task<ApplicationResult<object?>> SavedAsync(CancellationToken cancellationToken)
        => await imports.TrySaveAsync(cancellationToken)
            ? ApplicationResult<object?>.Success(Data: null)
            : Fail<object>(new ErrorModel((int)AssetErrorCode.ConcurrencyConflict, "Changed by another request.", "id"));

    public async Task<ApplicationResult<BrokerResultsOutput?>> ResultsAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken)
    {
        var (broker, currency, error) = await OpenAsync(accountId, brokerId, edit: false, cancellationToken);
        if (broker is null)
        {
            return Fail<BrokerResultsOutput>(error!);
        }

        var saved = await holdings.ListByBrokerAsync(accountId, brokerId, cancellationToken);
        var activities = await imports.ListActivitiesAsync(accountId, brokerId, cancellationToken);
        var batches = await imports.ListImportsAsync(accountId, brokerId, cancellationToken);

        var sales = saved.SelectMany(h =>
        {
            var results = h.ComputePosition().SaleResults!;
            return h.Trades.Select(t => (t.Date.Year, Result: results.GetValueOrDefault(t.Id), t.Fees));
        }).ToList();

        decimal Sum(int year, BrokerActivityKind kind) => activities.Where(a => a.Date.Year == year && a.Kind == kind).Sum(a => a.Amount);

        var years = sales.Select(s => s.Year).Concat(activities.Select(a => a.Date.Year)).Distinct().OrderDescending()
            .Select(year => new BrokerYearResult(
                year,
                sales.Where(s => s.Year == year).Sum(s => s.Result) + Sum(year, BrokerActivityKind.Adjustment),
                Sum(year, BrokerActivityKind.Dividend) + Sum(year, BrokerActivityKind.ReturnOfCapital),
                Sum(year, BrokerActivityKind.Interest),
                sales.Where(s => s.Year == year).Sum(s => s.Fees) - Sum(year, BrokerActivityKind.Fee),
                Sum(year, BrokerActivityKind.Deposit),
                -Sum(year, BrokerActivityKind.Withdrawal)))
            .ToList();

        return ApplicationResult<BrokerResultsOutput?>.Success(Data: new BrokerResultsOutput(
            currency,
            years,
            activities.OrderByDescending(a => a.Date).Select(a => new BrokerActivityOutput(a.Id, (int)a.Kind, a.Date, a.Amount, a.Ticker, a.Name)).ToList(),
            batches.OrderByDescending(b => b.CreatedAt).Select(ToOutput).ToList()));
    }

    private static HoldingTrade? ToTrade(BrokerImportRow row, Guid holdingId, Guid accountId, Guid importId, DateTime utcNow)
    {
        var (_, trade) = HoldingTrade.Create(
            holdingId, accountId, BrokerRowKinds.TradeKind(row.Kind), row.Date!.Value, row.Quantity!.Value, BrokerRowValidator.PriceOf(row), utcNow);

        // the time only orders the trades of the day the row states
        var executedAt = row.ExecutedAt is { } at && DateOnly.FromDateTime(at) == row.Date
            ? DateTime.SpecifyKind(at, DateTimeKind.Unspecified)
            : (DateTime?)null;
        trade?.SetImport(importId, row.Key, executedAt, row.Fees, row.Result);
        return trade;
    }

    /// <summary>The asset a row belongs to: the same ISIN or, when one of them is not known, the same ticker.</summary>
    private sealed record HoldingGroup(string Ticker, string Name, string? Isin, Guid HoldingId)
    {
        public static HoldingGroup Match(List<HoldingGroup> groups, BrokerImportRow row)
        {
            var isin = row.Isin?.Trim().ToUpperInvariant();
            var ticker = row.Ticker!.Trim().ToUpperInvariant();
            var found = (isin is null ? null : groups.FirstOrDefault(g => g.Isin == isin))
                        ?? groups.FirstOrDefault(g => g.Ticker == ticker && (g.Isin is null || isin is null));
            if (found is null)
            {
                found = new HoldingGroup(ticker, Clip(row.Name) ?? ticker, isin, Guid.NewGuid());
                groups.Add(found);
            }
            else if (found.Isin is null && isin is not null)
            {
                groups[groups.IndexOf(found)] = found with { Isin = isin };
            }

            return found;
        }
    }

    private static string? Clip(string? name)
        => ImportValues.Clean(name) is { } n ? n[..Math.Min(n.Length, Holding.MaxNameLength)] : null;

    private async Task<(Asset? Broker, string Currency, ErrorModel? Error)> OpenAsync(
        Guid accountId, Guid brokerId, bool edit, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView || (edit && !access.CanEdit))
        {
            return (null, string.Empty, new ErrorModel((int)AssetErrorCode.Forbidden, "Forbidden.", "accountId"));
        }

        var broker = await brokers.GetBrokerAsync(accountId, brokerId, cancellationToken);
        return broker is null
            ? (null, string.Empty, new ErrorModel((int)AssetErrorCode.AssetNotFound, "Broker not found.", "brokerId"))
            : (broker, broker.Currency ?? access.Currency, null);
    }

    private static BrokerImportOutput ToOutput(BrokerImport import)
        => new(import.Id, import.FileNames, import.TradesCount, import.ActivitiesCount, import.CreatedAt);

    private static ErrorModel FileInvalid(string? name)
        => new((int)AssetErrorCode.ImportFileInvalid, $"File not accepted: {name}", "files");

    private static ErrorModel NotRecognized(string name)
        => new((int)AssetErrorCode.ImportFileNotRecognized, $"Format not recognized: {name}", "files");

    private static ErrorModel TooManyRows()
        => new((int)AssetErrorCode.ImportTooManyRows, $"At most {BrokerImportLimits.MaxRows} rows.", "files");

    private static ErrorModel AiUnavailable()
        => new((int)AssetErrorCode.AiUnavailable, "The AI could not read this file now.", "ai");

    private static ApplicationResult<T?> Fail<T>(ErrorModel error) where T : class => ApplicationResult<T?>.Failure([error]);

    private static ApplicationResult<BrokerImportOutput?> FromDomain(DomainResult result)
        => ApplicationResult<BrokerImportOutput?>.Failure(
            result.Errors.Select(e => new ErrorModel((int)e.Error, e.Message, e.FieldName ?? string.Empty)).ToList());
}

/// <summary>
/// What the AI sees of a table: its header, a few rows and the distinct values of the columns with few of them (the row
/// types). The size does not grow with the file. Notes, account numbers and e-mails are left out.
/// </summary>
public static partial class TableSample
{
    private const int FirstRows = 10;
    private const int MaxColumns = 60;
    private const int MaxDistinct = 40;
    private const int MaxText = 60;
    private const string Hidden = "[hidden]";

    private static readonly string[] PrivateHeaders =
        ["note", "nota", "observ", "comment", "coment", "iban", "account number", "account no", "numero da conta", "numero de cuenta", "email", "e-mail"];

    [GeneratedRegex(@"\b[A-Z]{2}[A-Z0-9]{9}[0-9]\b")]
    private static partial Regex Isin();

    /// <summary>An e-mail, an IBAN, or a number too long to be a value: nine digits or more, spaces and dashes allowed.</summary>
    [GeneratedRegex(@"[^\s@]+@[^\s@]+|\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){3,7}(?: ?[A-Z0-9]{1,3})?\b|(?<![\d.,])\d(?:[ -]?\d){8,}(?![\d.,])")]
    private static partial Regex Private();

    public static string Of(IReadOnlyList<TableRow> table)
    {
        var columns = Math.Min(MaxColumns, table.Count == 0 ? 0 : table.Max(r => r.Cells.Count));
        var hidden = Enumerable.Range(0, columns)
            .Where(c => table.Take(FirstRows).Select(r => ImportValues.Fold(r.Cell(c).Text)).Any(t => PrivateHeaders.Any(h => t.StartsWith(h, StringComparison.Ordinal))))
            .ToHashSet();

        var text = new StringBuilder();
        _ = text.AppendLine("First rows (line number, then column:value):");
        foreach (var row in table.Take(FirstRows))
        {
            _ = text.Append(row.Line).Append(" => ");
            _ = text.AppendJoin(" ; ", Enumerable.Range(0, columns).Where(c => !row.Cell(c).IsEmpty)
                .Select(c => $"{c}:{(hidden.Contains(c) ? Hidden : Show(row.Cell(c).Text))}"));
            _ = text.AppendLine();
        }

        _ = text.AppendLine().AppendLine("Columns with few different values in the whole file (column => values):");
        foreach (var c in Enumerable.Range(0, columns).Where(c => !hidden.Contains(c)))
        {
            var values = table.Skip(1).Select(r => r.Cell(c)).Where(v => !v.IsEmpty && v.Number is null && v.Date is null)
                .Select(v => Show(v.Text)).Where(v => v.Any(char.IsLetter)).Distinct(StringComparer.Ordinal).Take(MaxDistinct + 1).ToList();
            if (values.Count is > 0 and <= MaxDistinct)
            {
                _ = text.Append(c).Append(" => ").AppendJoin(" | ", values).AppendLine();
            }
        }

        return text.ToString();
    }

    private static string Show(string text)
    {
        var clean = text.Trim().ReplaceLineEndings(" ");
        clean = Isin().IsMatch(clean) || ImportValues.DateOf(clean, "dmy") is not null || ImportValues.DateOf(clean, "mdy") is not null ? clean : Private().Replace(clean, Hidden);
        return clean.Length > MaxText ? clean[..MaxText] : clean;
    }
}
