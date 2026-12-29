using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.Application;

public interface IHoldingsService
{
    Task<ApplicationResult<IReadOnlyList<HoldingOutput>>> ListByBrokerAsync(Guid accountId, Guid brokerId, CancellationToken cancellationToken);
    Task<ApplicationResult<HoldingOutput>> CreateHoldingAsync(Guid accountId, Guid brokerId, CreateHoldingInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<HoldingOutput>> UpdateHoldingAsync(Guid accountId, Guid brokerId, Guid holdingId, UpdateHoldingInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<object?>> DeleteHoldingAsync(Guid accountId, Guid brokerId, Guid holdingId, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<HoldingOutput>> AddTradeAsync(Guid accountId, Guid brokerId, Guid holdingId, HoldingTradeInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<HoldingOutput>> UpdateTradeAsync(Guid accountId, Guid brokerId, Guid holdingId, Guid tradeId, HoldingTradeInput input, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<HoldingOutput>> DeleteTradeAsync(Guid accountId, Guid brokerId, Guid holdingId, Guid tradeId, Guid actorUserId, CancellationToken cancellationToken);
    Task<ApplicationResult<IReadOnlyList<ExchangeRateOutput>>> ListExchangeRatesAsync(Guid accountId, CancellationToken cancellationToken);
    Task<ApplicationResult<ExchangeRateOutput>> UpsertExchangeRateAsync(Guid accountId, UpsertExchangeRateInput input, Guid actorUserId, CancellationToken cancellationToken);
}

public sealed class HoldingsService(
    IHoldingRepository repository,
    IBrokerRepository brokerRepository,
    IAccountsGateway accountsGateway,
    TimeProvider clock) : IHoldingsService
{
    public async Task<ApplicationResult<IReadOnlyList<HoldingOutput>>> ListByBrokerAsync(
        Guid accountId, Guid brokerId, CancellationToken cancellationToken)
    {
        var access = await accountsGateway.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return Forbidden<IReadOnlyList<HoldingOutput>>();
        }

        var broker = await brokerRepository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<IReadOnlyList<HoldingOutput>>("Broker not found.");
        }

        var holdings = await repository.ListByBrokerAsync(accountId, brokerId, cancellationToken);
        return ApplicationResult<IReadOnlyList<HoldingOutput>>.Success(Data: holdings.Select(ToOutput).ToList());
    }

    public async Task<ApplicationResult<HoldingOutput>> CreateHoldingAsync(
        Guid accountId, Guid brokerId, CreateHoldingInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accountsGateway.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<HoldingOutput>();
        }

        var broker = await brokerRepository.GetBrokerAsync(accountId, brokerId, cancellationToken);
        if (broker is null)
        {
            return NotFound<HoldingOutput>("Broker not found.");
        }

        if (input.PartId.HasValue && input.PartId.Value != Guid.Empty)
        {
            var part = await brokerRepository.GetPartAsync(accountId, brokerId, input.PartId.Value, cancellationToken);
            if (part is null)
            {
                return NotFound<HoldingOutput>("Broker part not found.");
            }
        }

        var utcNow = clock.GetUtcNow().UtcDateTime;
        var (result, holding) = Holding.Create(
            brokerId,
            accountId,
            input.PartId,
            input.Ticker,
            input.Name,
            input.ClassKey,
            input.Price,
            input.PriceDate,
            utcNow);

        if (result.IsFailure || holding is null)
        {
            return FromDomainFailure<HoldingOutput>(result);
        }

        if (!TrySetIsin(holding, input.Isin, utcNow))
        {
            return InvalidIsin();
        }

        await repository.AddAsync(holding, cancellationToken);

        if (input.InitialTrade is not null)
        {
            var (tradeRes, trade) = HoldingTrade.Create(
                holding.Id,
                accountId,
                (HoldingTradeKind)input.InitialTrade.Kind,
                input.InitialTrade.Date,
                input.InitialTrade.Quantity,
                input.InitialTrade.Price,
                utcNow);
            if (tradeRes.IsFailure || trade is null)
            {
                return FromDomainFailure<HoldingOutput>(tradeRes);
            }

            await repository.AddTradeAsync(trade, cancellationToken);
        }

        await repository.SaveChangesAsync(cancellationToken);

        var saved = await repository.GetByIdAsync(accountId, brokerId, holding.Id, cancellationToken) ?? holding;
        return ApplicationResult<HoldingOutput>.Success(Data: ToOutput(saved));
    }

    public async Task<ApplicationResult<HoldingOutput>> UpdateHoldingAsync(
        Guid accountId, Guid brokerId, Guid holdingId, UpdateHoldingInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accountsGateway.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<HoldingOutput>();
        }

        var holding = await repository.GetByIdAsync(accountId, brokerId, holdingId, cancellationToken);
        if (holding is null)
        {
            return NotFound<HoldingOutput>("Holding not found.");
        }

        if (input.PartId.HasValue && input.PartId.Value != Guid.Empty)
        {
            var part = await brokerRepository.GetPartAsync(accountId, brokerId, input.PartId.Value, cancellationToken);
            if (part is null)
            {
                return NotFound<HoldingOutput>("Broker part not found.");
            }
        }

        var utcNow = clock.GetUtcNow().UtcDateTime;
        var res = holding.Update(input.PartId, input.Ticker, input.Name, input.ClassKey, input.Price, input.PriceDate, utcNow);
        if (res.IsFailure)
        {
            return FromDomainFailure<HoldingOutput>(res);
        }

        if (!TrySetIsin(holding, input.Isin, clock.GetUtcNow().UtcDateTime))
        {
            return InvalidIsin();
        }

        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<HoldingOutput>.Success(Data: ToOutput(holding));
    }

    /// <summary>Without an ISIN the holding keeps what it has. False when what was typed is not one.</summary>
    private static bool TrySetIsin(Holding holding, string? isin, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(isin))
        {
            return true;
        }

        if (!SecurityFacts.IsIsin(isin.Trim().ToUpperInvariant()))
        {
            return false;
        }

        holding.SetIsin(isin, utcNow);
        return true;
    }

    private static ApplicationResult<HoldingOutput> InvalidIsin()
        => ApplicationResult<HoldingOutput>.Failure([new ErrorModel((int)AssetErrorCode.InvalidTaxData, "Invalid ISIN.", "isin")]);

    public async Task<ApplicationResult<object?>> DeleteHoldingAsync(
        Guid accountId, Guid brokerId, Guid holdingId, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accountsGateway.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return ApplicationResult<object?>.Failure([new ErrorModel((int)AssetErrorCode.Forbidden, "Forbidden", "accountId")]);
        }

        var holding = await repository.GetByIdAsync(accountId, brokerId, holdingId, cancellationToken);
        if (holding is null)
        {
            return ApplicationResult<object?>.Failure([new ErrorModel((int)AssetErrorCode.AssetNotFound, "Holding not found.", "holdingId")]);
        }

        await repository.DeleteAsync(holding, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<object?>.Success(Data: null);
    }

    public async Task<ApplicationResult<HoldingOutput>> AddTradeAsync(
        Guid accountId, Guid brokerId, Guid holdingId, HoldingTradeInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accountsGateway.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<HoldingOutput>();
        }

        var holding = await repository.GetByIdAsync(accountId, brokerId, holdingId, cancellationToken);
        if (holding is null)
        {
            return NotFound<HoldingOutput>("Holding not found.");
        }

        var utcNow = clock.GetUtcNow().UtcDateTime;
        var (res, trade) = HoldingTrade.Create(
            holding.Id,
            accountId,
            (HoldingTradeKind)input.Kind,
            input.Date,
            input.Quantity,
            input.Price,
            utcNow);

        if (res.IsFailure || trade is null)
        {
            return FromDomainFailure<HoldingOutput>(res);
        }

        await repository.AddTradeAsync(trade, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);

        var refreshed = await repository.GetByIdAsync(accountId, brokerId, holdingId, cancellationToken) ?? holding;
        return ApplicationResult<HoldingOutput>.Success(Data: ToOutput(refreshed));
    }

    public async Task<ApplicationResult<HoldingOutput>> UpdateTradeAsync(
        Guid accountId, Guid brokerId, Guid holdingId, Guid tradeId, HoldingTradeInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accountsGateway.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<HoldingOutput>();
        }

        var holding = await repository.GetByIdAsync(accountId, brokerId, holdingId, cancellationToken);
        if (holding is null)
        {
            return NotFound<HoldingOutput>("Holding not found.");
        }

        var trade = await repository.GetTradeAsync(accountId, holdingId, tradeId, cancellationToken);
        if (trade is null)
        {
            return NotFound<HoldingOutput>("Trade not found.");
        }

        var res = trade.Update((HoldingTradeKind)input.Kind, input.Date, input.Quantity, input.Price);
        if (res.IsFailure)
        {
            return FromDomainFailure<HoldingOutput>(res);
        }

        await repository.SaveChangesAsync(cancellationToken);
        var refreshed = await repository.GetByIdAsync(accountId, brokerId, holdingId, cancellationToken) ?? holding;
        return ApplicationResult<HoldingOutput>.Success(Data: ToOutput(refreshed));
    }

    public async Task<ApplicationResult<HoldingOutput>> DeleteTradeAsync(
        Guid accountId, Guid brokerId, Guid holdingId, Guid tradeId, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accountsGateway.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<HoldingOutput>();
        }

        var holding = await repository.GetByIdAsync(accountId, brokerId, holdingId, cancellationToken);
        if (holding is null)
        {
            return NotFound<HoldingOutput>("Holding not found.");
        }

        var trade = await repository.GetTradeAsync(accountId, holdingId, tradeId, cancellationToken);
        if (trade is null)
        {
            return NotFound<HoldingOutput>("Trade not found.");
        }

        await repository.DeleteTradeAsync(trade, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);

        var refreshed = await repository.GetByIdAsync(accountId, brokerId, holdingId, cancellationToken) ?? holding;
        return ApplicationResult<HoldingOutput>.Success(Data: ToOutput(refreshed));
    }

    public async Task<ApplicationResult<IReadOnlyList<ExchangeRateOutput>>> ListExchangeRatesAsync(
        Guid accountId, CancellationToken cancellationToken)
    {
        var access = await accountsGateway.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return Forbidden<IReadOnlyList<ExchangeRateOutput>>();
        }

        var rates = await repository.ListExchangeRatesAsync(accountId, cancellationToken);
        return ApplicationResult<IReadOnlyList<ExchangeRateOutput>>.Success(Data: rates.Select(ToRateOutput).ToList());
    }

    public async Task<ApplicationResult<ExchangeRateOutput>> UpsertExchangeRateAsync(
        Guid accountId, UpsertExchangeRateInput input, Guid actorUserId, CancellationToken cancellationToken)
    {
        var access = await accountsGateway.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanEdit)
        {
            return Forbidden<ExchangeRateOutput>();
        }

        var utcNow = clock.GetUtcNow().UtcDateTime;
        var date = input.Date ?? DateOnly.FromDateTime(utcNow);
        var normalized = input.Currency?.Trim().ToUpperInvariant() ?? string.Empty;

        var existing = string.IsNullOrEmpty(normalized)
            ? null
            : await repository.GetExchangeRateAsync(accountId, normalized, cancellationToken);

        if (existing is not null)
        {
            var res = existing.Update(input.UnitsPerAccountUnit, date, utcNow);
            if (res.IsFailure)
            {
                return FromDomainFailure<ExchangeRateOutput>(res);
            }

            await repository.SaveChangesAsync(cancellationToken);
            return ApplicationResult<ExchangeRateOutput>.Success(Data: ToRateOutput(existing));
        }

        var (createRes, rate) = ExchangeRate.Create(accountId, input.Currency ?? string.Empty, input.UnitsPerAccountUnit, date, utcNow);
        if (createRes.IsFailure || rate is null)
        {
            return FromDomainFailure<ExchangeRateOutput>(createRes);
        }

        await repository.AddExchangeRateAsync(rate, cancellationToken);
        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<ExchangeRateOutput>.Success(Data: ToRateOutput(rate));
    }

    public static HoldingOutput ToOutput(Holding h)
    {
        var pos = h.ComputePosition();
        var results = pos.SaleResults ?? new Dictionary<Guid, decimal>();
        var trades = h.Trades
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.ExecutedAt)
            .ThenByDescending(t => t.CreatedAt)
            .Select(t => new HoldingTradeOutput(
                t.Id, t.HoldingId, (int)t.Kind, t.Date, t.Quantity, t.Price, t.CreatedAt, t.Fees,
                t.Kind == HoldingTradeKind.Sell ? results.GetValueOrDefault(t.Id) : null, t.ExecutedAt, t.ImportId is not null))
            .ToList();

        return new HoldingOutput(
            h.Id,
            h.BrokerId,
            h.PartId,
            h.Ticker,
            h.Name,
            h.ClassKey,
            h.Price,
            h.PriceDate,
            pos.Quantity,
            pos.AveragePrice,
            pos.CurrentValue,
            pos.Oversold,
            trades,
            h.Isin,
            pos.RealizedResult);
    }

    private static ExchangeRateOutput ToRateOutput(ExchangeRate r)
        => new(r.Id, r.Currency, r.UnitsPerAccountUnit, r.Date, r.UpdatedAt);

    private static ApplicationResult<T> Forbidden<T>() where T : class
        => ApplicationResult<T>.Failure([new ErrorModel((int)AssetErrorCode.Forbidden, "Forbidden", "accountId")]);

    private static ApplicationResult<T> NotFound<T>(string message) where T : class
        => ApplicationResult<T>.Failure([new ErrorModel((int)AssetErrorCode.AssetNotFound, message, "id")]);

    private static ApplicationResult<T> FromDomainFailure<T>(DomainResult result) where T : class
        => ApplicationResult<T>.Failure(result.Errors
            .Select(e => new ErrorModel((int)e.Error, e.Message, e.FieldName ?? string.Empty))
            .ToList());
}
