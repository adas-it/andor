namespace Andor.Assets.Contracts;

public sealed record HoldingTradeOutput(
    Guid Id,
    Guid HoldingId,
    int Kind,
    DateOnly Date,
    decimal Quantity,
    decimal Price,
    DateTime CreatedAt,
    decimal Fees = 0m,
    decimal? Result = null,
    DateTime? ExecutedAt = null,
    bool Imported = false);

public sealed record HoldingOutput(
    Guid Id,
    Guid BrokerId,
    Guid? PartId,
    string Ticker,
    string Name,
    string ClassKey,
    decimal Price,
    DateOnly? PriceDate,
    decimal Quantity,
    decimal AveragePrice,
    decimal CurrentValue,
    bool Oversold,
    IReadOnlyList<HoldingTradeOutput> Trades,
    string? Isin = null,
    decimal RealizedResult = 0m);

public sealed record HoldingTradeInput(
    int Kind,
    DateOnly Date,
    decimal Quantity,
    decimal Price);

public sealed record CreateHoldingInput(
    string Ticker,
    string Name,
    string ClassKey,
    Guid? PartId = null,
    decimal Price = 0m,
    DateOnly? PriceDate = null,
    HoldingTradeInput? InitialTrade = null,
    string? Isin = null);

public sealed record UpdateHoldingInput(
    string Ticker,
    string Name,
    string ClassKey,
    Guid? PartId = null,
    decimal Price = 0m,
    DateOnly? PriceDate = null,
    string? Isin = null);

public sealed record ExchangeRateOutput(
    Guid Id,
    string Currency,
    decimal UnitsPerAccountUnit,
    DateOnly Date,
    DateTime UpdatedAt);

public sealed record UpsertExchangeRateInput(
    string Currency,
    decimal UnitsPerAccountUnit,
    DateOnly? Date = null);
