using Andor.Assets.Contracts;
using Andor.Assets.Domain;

namespace Andor.Assets.Application.Import;

/// <summary>The row types of the template, as they travel in <see cref="BrokerImportRow.Kind"/>.</summary>
public static class BrokerRowKinds
{
    public const string Buy = "buy";
    public const string Sell = "sell";
    public const string Split = "split";
    public const string Bonus = "bonus";
    public const string Dividend = "dividend";
    public const string ReturnOfCapital = "return-of-capital";
    public const string Interest = "interest";
    public const string Fee = "fee";
    public const string Adjustment = "adjustment";
    public const string Deposit = "deposit";
    public const string Withdrawal = "withdrawal";

    public static readonly IReadOnlyList<string> All =
        [Buy, Sell, Dividend, Deposit, Withdrawal, Fee, Interest, Bonus, Split, ReturnOfCapital, Adjustment];

    public static bool IsTrade(string kind) => kind is Buy or Sell or Split or Bonus;

    public static HoldingTradeKind TradeKind(string kind) => kind switch
    {
        Sell => HoldingTradeKind.Sell,
        Split => HoldingTradeKind.Split,
        _ => HoldingTradeKind.Buy,
    };

    public static BrokerActivityKind ActivityKind(string kind) => kind switch
    {
        Dividend => BrokerActivityKind.Dividend,
        ReturnOfCapital => BrokerActivityKind.ReturnOfCapital,
        Interest => BrokerActivityKind.Interest,
        Fee => BrokerActivityKind.Fee,
        Deposit => BrokerActivityKind.Deposit,
        Withdrawal => BrokerActivityKind.Withdrawal,
        _ => BrokerActivityKind.Adjustment,
    };

    /// <summary>What a fee or a withdrawal takes from the account is negative, whatever sign the file uses.</summary>
    public static decimal SignedAmount(string kind, decimal total) => kind switch
    {
        Fee or Withdrawal => -Math.Abs(total),
        Deposit => Math.Abs(total),
        _ => total,
    };
}

public static class BrokerImportLimits
{
    public const int MaxFiles = 10;
    public const long MaxFileBytes = 10 * 1024 * 1024;
    public const long MaxRequestBytes = 30 * 1024 * 1024;
    public const int MaxRows = 5000;
    public const int MaxDocumentPages = 20;
}

/// <summary>A cell as read: the text, plus the typed value when a workbook states it.</summary>
public sealed record TableCell(string Text, DateTime? Date = null, decimal? Number = null)
{
    public static readonly TableCell Empty = new(string.Empty);

    public bool IsEmpty => string.IsNullOrWhiteSpace(Text) && Date is null && Number is null;
}

public sealed record TableRow(int Line, IReadOnlyList<TableCell> Cells)
{
    public TableCell Cell(int? index) => index is { } i && i >= 0 && i < Cells.Count ? Cells[i] : TableCell.Empty;

    public string RawText => string.Join(" | ", Cells.Where(c => !c.IsEmpty).Select(c => c.Text.Trim()));
}

/// <summary>A row in the shape of the template, before it is compared with what is already saved.</summary>
public sealed record ReadRow(int Line, BrokerImportRow Row, IReadOnlyList<string> Errors);

public sealed record FileReading(string Source, IReadOnlyList<ReadRow> Rows, IReadOnlyList<(int Line, string Text)> Skipped);

public sealed record BrokerFile(string Name, string ContentType, byte[] Content);

public sealed record BrokerTemplateFile(byte[] Content, string ContentType, string FileName);

public interface IBrokerTableReader
{
    /// <summary>Rows of a .csv or .xlsx file; null when the file cannot be read as a table.</summary>
    IReadOnlyList<TableRow>? Read(BrokerFile file);
}

public interface IBrokerTemplateWriter
{
    /// <summary><paramref name="format"/>: xlsx | csv.</summary>
    BrokerTemplateFile Write(BrokerTemplateTexts texts, string currency, string format);
}

public sealed record AiTokenUse(string Model, long Input, long Output);

/// <summary>Where each template column is in an unknown table (0-based), found by the AI. The rows are read by code.</summary>
public sealed record BrokerColumnMapping
{
    /// <summary>Line number of the header, as shown to the AI.</summary>
    public int HeaderLine { get; init; }
    public int? Date { get; init; }
    public int? Time { get; init; }
    public int? Kind { get; init; }
    public int? Ticker { get; init; }
    public int? Name { get; init; }
    public int? Isin { get; init; }
    public int? Quantity { get; init; }
    public int? Price { get; init; }
    public int? PriceCurrency { get; init; }
    public int? ExchangeRate { get; init; }

    /// <summary>How the rate turns the price into the account's currency: price / rate, or price x rate.</summary>
    public bool RateDivides { get; init; }

    /// <summary>Columns with the money of the row; more than one when the file has it in several currencies.</summary>
    public IReadOnlyList<BrokerAmountColumn> Totals { get; init; } = [];
    public IReadOnlyList<BrokerAmountColumn> Fees { get; init; } = [];

    /// <summary>Of a dividend: the amount before the tax withheld abroad, and that tax.</summary>
    public IReadOnlyList<BrokerAmountColumn> Gross { get; init; } = [];
    public IReadOnlyList<BrokerAmountColumn> Taxes { get; init; } = [];

    /// <summary>The broker's own id of the row.</summary>
    public int? Id { get; init; }
    public int? Result { get; init; }
    public bool TotalIncludesFees { get; init; } = true;

    /// <summary>dmy, mdy or ymd.</summary>
    public string DateOrder { get; init; } = "dmy";
    public string DecimalSeparator { get; init; } = ".";
    public IReadOnlyList<BrokerKindMapping> Kinds { get; init; } = [];
}

public sealed record BrokerAmountColumn(int Column, int? Currency);

/// <summary>A value of the type column and what it means: a template type or one of the other answers of <see cref="MappedRowsReader"/>.</summary>
public sealed record BrokerKindMapping(string Value, string Kind);

public sealed record BrokerDocumentRow(
    string? Kind,
    string? Date,
    string? Time,
    string? Ticker,
    string? Name,
    string? Isin,
    decimal? Quantity,
    decimal? Total,
    decimal? Fees,
    decimal? Result,
    string? Currency,
    decimal? Gross = null,
    decimal? Tax = null,
    string? TaxCurrency = null);

public sealed record BrokerAiResult<T>(AssetExtractionStatus Status, T? Data, AiTokenUse? Use) where T : class;

public interface IBrokerFileAi
{
    bool IsConfigured { get; }

    /// <summary>Finds the columns of a table from its first rows and the values of its short lists.</summary>
    Task<BrokerAiResult<BrokerColumnMapping>> MapColumnsAsync(string tableSample, string currency, CancellationToken cancellationToken);

    /// <summary>Reads the rows of a PDF or an image.</summary>
    Task<BrokerAiResult<IReadOnlyList<BrokerDocumentRow>>> ReadDocumentAsync(BrokerFile file, string currency, CancellationToken cancellationToken);
}

/// <summary>The AI quota of the account's plan, kept by Accounts.</summary>
public sealed record AiAllowance(bool CanImport, int Used, long? Limit);

public interface IAiAllowanceGateway
{
    /// <summary>Null when Accounts does not answer.</summary>
    Task<AiAllowance?> GetAsync(Guid accountId, CancellationToken cancellationToken);

    Task RecordAsync(Guid accountId, AiTokenUse use, bool charged);
}

public interface IBrokerImportRepository
{
    Task<BrokerImport?> GetImportAsync(Guid accountId, Guid brokerId, Guid importId, CancellationToken cancellationToken);
    Task<List<BrokerImport>> ListImportsAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken);
    Task<List<BrokerActivity>> ListActivitiesAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken);

    /// <summary>The same rows, to be changed.</summary>
    Task<List<BrokerActivity>> ListActivitiesToEditAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken);
    Task<BrokerActivity?> GetActivityAsync(Guid accountId, Guid brokerId, Guid activityId, CancellationToken cancellationToken);
    Task AddAsync(BrokerImport import, IReadOnlyList<Holding> newHoldings, IReadOnlyList<HoldingTrade> trades,
        IReadOnlyList<BrokerActivity> activities, CancellationToken cancellationToken);
    Task RemoveActivityAsync(BrokerActivity activity, CancellationToken cancellationToken);

    /// <summary>Removes what the import saved, and the holdings that are left without any trade.</summary>
    Task RemoveImportAsync(BrokerImport import, CancellationToken cancellationToken);

    /// <summary>False when another request saved the same rows first.</summary>
    Task<bool> TrySaveAsync(CancellationToken cancellationToken);
}
