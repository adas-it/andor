namespace Andor.Assets.Contracts;

/// <summary>
/// One row of the Lemven template, whatever file it came from. <paramref name="Total"/> is what left or entered the broker
/// account, fees included; <paramref name="Quantity"/> of a split is the number of shares held after it. Of a dividend:
/// <paramref name="Gross"/> before the tax withheld abroad, <paramref name="Tax"/> that tax, and <paramref name="TaxNote"/> the
/// tax as written when it is in a currency that the file does not convert.
/// </summary>
public sealed record BrokerImportRow(
    string Key,
    string Kind,
    DateOnly? Date,
    DateTime? ExecutedAt = null,
    string? Ticker = null,
    string? Name = null,
    string? Isin = null,
    decimal? Quantity = null,
    decimal? Total = null,
    decimal Fees = 0m,
    decimal? Result = null,
    decimal? Gross = null,
    decimal? Tax = null,
    string? TaxNote = null);

/// <summary>
/// <paramref name="Errors"/>: field names to correct. <paramref name="Status"/>: new, imported (the same row of the same
/// file is already saved), similar (another record has the same date, kind, asset and value) or completes (the dividend is
/// saved, and this row brings the gross amount or the tax that it lacks).
/// </summary>
public sealed record BrokerImportPreviewRow(
    int FileIndex,
    int Line,
    BrokerImportRow Row,
    string Status,
    IReadOnlyList<string> Errors);

public sealed record BrokerImportSkippedRow(int FileIndex, int Line, string Text);

/// <summary><paramref name="Source"/>: template or ai.</summary>
public sealed record BrokerImportFileOutput(string Name, string Source, int Rows);

/// <summary>A sale that only closes if the shares were split before it, which the file does not state.</summary>
public sealed record BrokerImportSplitSuggestion(BrokerImportRow Row, decimal QuantityBefore, int Ratio);

public sealed record BrokerImportPosition(string Ticker, string Name, decimal Quantity);

public sealed record BrokerImportAiUsage(int Used, long? Limit);

public sealed record BrokerImportPreviewOutput(
    string Currency,
    IReadOnlyList<BrokerImportFileOutput> Files,
    IReadOnlyList<BrokerImportPreviewRow> Rows,
    IReadOnlyList<BrokerImportSkippedRow> Skipped,
    IReadOnlyList<BrokerImportSplitSuggestion> Splits,
    IReadOnlyList<string> IncompleteTickers,
    IReadOnlyList<BrokerImportPosition> OpenPositions,
    BrokerImportAiUsage? AiUsage);

/// <summary><paramref name="ImportId"/> is created by the client: the same confirmation sent twice is saved once.</summary>
public sealed record ConfirmBrokerImportInput(Guid ImportId, List<string> FileNames, List<BrokerImportRow> Rows);

public sealed record BrokerImportOutput(
    Guid Id,
    string FileNames,
    int TradesCount,
    int ActivitiesCount,
    DateTime CreatedAt,
    int CompletedCount = 0);

public sealed record BrokerYearResult(
    int Year,
    decimal SalesResult,
    decimal Dividends,
    decimal Interest,
    decimal Fees,
    decimal Deposits,
    decimal Withdrawals);

public sealed record BrokerActivityOutput(Guid Id, int Kind, DateOnly Date, decimal Amount, string? Ticker, string? Name);

public sealed record BrokerResultsOutput(
    string Currency,
    IReadOnlyList<BrokerYearResult> Years,
    IReadOnlyList<BrokerActivityOutput> Activities,
    IReadOnlyList<BrokerImportOutput> Imports);
