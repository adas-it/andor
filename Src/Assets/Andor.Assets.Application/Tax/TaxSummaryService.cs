using Andor.Assets.Application.Import;
using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.Application.Tax;

public interface ITaxSummaryService
{
    Task<ApplicationResult<TaxSummaryOutput?>> GetAsync(Guid accountId, int? year, CancellationToken cancellationToken);
    Task<ApplicationResult<BrokerTemplateFile?>> FileAsync(Guid accountId, int? year, string? lang, CancellationToken cancellationToken);
    Task<ApplicationResult<object?>> SetBrokerCountryAsync(Guid accountId, Guid brokerId, SetBrokerCountryInput input, CancellationToken cancellationToken);
    Task<ApplicationResult<object?>> SetSecurityAsync(Guid accountId, Guid holdingId, SetSecurityTaxInput input, CancellationToken cancellationToken);
    Task<ApplicationResult<object?>> SetDividendAsync(Guid accountId, Guid activityId, SetDividendTaxInput input, CancellationToken cancellationToken);
    Task<ApplicationResult<IReadOnlyList<SecurityOutput>?>> FindSecuritiesAsync(Guid accountId, string? ticker, CancellationToken cancellationToken);
}

/// <summary>Reads everything of the account at once: a sale of this year may come from a purchase of any earlier one.</summary>
public interface ITaxSummaryRepository
{
    Task<List<Holding>> ListHoldingsAsync(Guid accountId, bool toEdit, CancellationToken cancellationToken);

    /// <summary>Dividends and interest.</summary>
    Task<List<BrokerActivity>> ListIncomeAsync(Guid accountId, CancellationToken cancellationToken);
    Task<BrokerActivity?> GetActivityAsync(Guid accountId, Guid activityId, CancellationToken cancellationToken);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

public sealed class TaxSummaryService(
    ITaxSummaryRepository repository,
    IBrokerRepository brokers,
    ISecurityRepository securities,
    IAccountsGateway accounts,
    ITaxWorkbookWriter writer,
    TimeProvider clock) : ITaxSummaryService
{
    private const string Euro = "EUR";
    private const int MinYear = 1950;

    /// <summary>Gains of assets held for less than this may have to be added to the other income (CIRS, article 72).</summary>
    private const int ShortHoldingDays = 365;

    public async Task<ApplicationResult<TaxSummaryOutput?>> GetAsync(Guid accountId, int? year, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return Forbidden<TaxSummaryOutput>();
        }

        var holdings = await repository.ListHoldingsAsync(accountId, false, cancellationToken);
        var income = await repository.ListIncomeAsync(accountId, cancellationToken);
        var years = holdings.SelectMany(h => h.Trades).Where(t => t.Kind == HoldingTradeKind.Sell).Select(t => t.Date.Year)
            .Concat(income.Where(a => a.Kind == BrokerActivityKind.Dividend).Select(a => a.Date.Year))
            .Distinct()
            .OrderDescending()
            .ToList();
        var current = clock.GetUtcNow().Year;
        var latest = years.Count > 0 ? years[0] : current;
        var chosen = year is >= MinYear && year <= current ? year.Value : latest;

        var rows = new List<TaxBrokerOutput>();
        foreach (var broker in await brokers.ListAllBrokersAsync(accountId, cancellationToken))
        {
            var row = Broker(broker, broker.Currency ?? access.Currency,
                holdings.Where(h => h.BrokerId == broker.Id).ToList(), income.Where(a => a.BrokerId == broker.Id).ToList(), chosen);
            if (row is not null)
            {
                rows.Add(row);
            }
        }

        return ApplicationResult<TaxSummaryOutput?>.Success(Data: new TaxSummaryOutput(chosen, years, access.CanEdit, rows));
    }

    public async Task<ApplicationResult<BrokerTemplateFile?>> FileAsync(Guid accountId, int? year, string? lang, CancellationToken cancellationToken)
    {
        var summary = await GetAsync(accountId, year, cancellationToken);
        return summary is { IsSuccess: true, Data: { } data }
            ? ApplicationResult<BrokerTemplateFile?>.Success(Data: writer.Write(TaxSummaryTexts.For(lang), data))
            : ApplicationResult<BrokerTemplateFile?>.Failure([.. summary.Errors]);
    }

    public async Task<ApplicationResult<object?>> SetBrokerCountryAsync(
        Guid accountId, Guid brokerId, SetBrokerCountryInput input, CancellationToken cancellationToken)
    {
        if (!await CanEditAsync(accountId, cancellationToken))
        {
            return Forbidden<object>();
        }

        var broker = await brokers.GetBrokerAsync(accountId, brokerId, cancellationToken);
        return broker is null ? NotFound() : await SaveAsync(broker.SetBrokerCountry(input.Country, Now), cancellationToken);
    }

    public async Task<ApplicationResult<object?>> SetSecurityAsync(
        Guid accountId, Guid holdingId, SetSecurityTaxInput input, CancellationToken cancellationToken)
    {
        if (!await CanEditAsync(accountId, cancellationToken))
        {
            return Forbidden<object>();
        }

        var holdings = await repository.ListHoldingsAsync(accountId, true, cancellationToken);
        if (holdings.Find(h => h.Id == holdingId) is not { } chosen)
        {
            return NotFound();
        }

        var result = DomainResult.Success();
        foreach (var holding in holdings.Where(h => SameSecurity(h, chosen)))
        {
            result = holding.SetTax(input.Country, input.Code, input.Listed, Now);
            if (result.IsFailure)
            {
                break;
            }
        }

        return await SaveAsync(result, cancellationToken);
    }

    public async Task<ApplicationResult<object?>> SetDividendAsync(
        Guid accountId, Guid activityId, SetDividendTaxInput input, CancellationToken cancellationToken)
    {
        if (!await CanEditAsync(accountId, cancellationToken))
        {
            return Forbidden<object>();
        }

        var activity = await repository.GetActivityAsync(accountId, activityId, cancellationToken);
        return activity is null
            ? NotFound()
            : await SaveAsync(
                activity.SetTax(input.Gross, input.ForeignTax, input.PortugueseTax, input.PayerTaxId, input.Country, input.Code), cancellationToken);
    }

    public async Task<ApplicationResult<IReadOnlyList<SecurityOutput>?>> FindSecuritiesAsync(
        Guid accountId, string? ticker, CancellationToken cancellationToken)
    {
        var access = await accounts.GetAccessAsync(accountId, cancellationToken);
        if (!access.IsMember || !access.CanView)
        {
            return Forbidden<IReadOnlyList<SecurityOutput>>();
        }

        var symbol = ticker?.Trim().ToUpperInvariant() ?? string.Empty;
        var found = symbol.Length is 0 or > Security.MaxTickerLength ? [] : await securities.ListByTickerAsync(symbol, cancellationToken);
        return ApplicationResult<IReadOnlyList<SecurityOutput>?>.Success(
            Data: found.Select(s => new SecurityOutput(s.Isin, s.Ticker, s.Country, s.TaxCode)).ToList());
    }

    // ==============================|| ONE BROKER ||============================== //

    private static TaxBrokerOutput? Broker(Asset broker, string currency, List<Holding> holdings, List<BrokerActivity> income, int year)
    {
        var dividends = income.Where(a => a.Kind == BrokerActivityKind.Dividend && a.Date.Year == year).OrderBy(a => a.Date).ToList();
        var hasInterest = income.Exists(a => a.Kind == BrokerActivityKind.Interest && a.Date.Year == year);
        var hasSales = holdings.Exists(h => h.Trades.Any(t => t.Kind == HoldingTradeKind.Sell && t.Date.Year == year));
        if (dividends.Count == 0 && !hasSales && !hasInterest)
        {
            return null;
        }

        var supported = string.Equals(currency, Euro, StringComparison.OrdinalIgnoreCase);
        return new TaxBrokerOutput(broker.Id, broker.Name, currency, broker.BrokerCountry, TaxCountries.NumberOf(broker.BrokerCountry), supported,
            hasInterest,
            supported ? Sales(holdings, year) : [],
            supported ? dividends.Select(d => Dividend(d, broker, holdings)).ToList() : []);
    }

    private static List<TaxSaleOutput> Sales(List<Holding> holdings, int year)
    {
        // an ISIN tells the security; a holding typed without it joins the one with the same ticker
        var isinOf = holdings.Where(h => h.Isin is not null).GroupBy(h => h.Ticker, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Isin!, StringComparer.OrdinalIgnoreCase);
        var byId = holdings.ToDictionary(h => h.Id);
        return holdings
            .GroupBy(h => h.Isin ?? isinOf.GetValueOrDefault(h.Ticker) ?? h.Ticker, StringComparer.OrdinalIgnoreCase)
            .SelectMany(g => SaleLots.Of(g.SelectMany(h => h.Trades)))
            .Where(l => l.Sale.Date.Year == year)
            .OrderBy(l => l.Sale.Date)
            .ThenBy(l => l.Sale.ExecutedAt)
            .Select(l => Sale(l, byId[l.Sale.HoldingId], isinOf))
            .ToList();
    }

    private static TaxSaleOutput Sale(SaleLot lot, Holding holding, Dictionary<string, string> isinOf)
    {
        var isin = holding.Isin ?? isinOf.GetValueOrDefault(holding.Ticker);
        var country = holding.TaxCountry ?? SecurityFacts.CountryOf(isin, holding.Ticker);
        var warnings = new List<string>();
        AddIf(warnings, lot.PurchaseDate is null, TaxWarnings.MissingPurchase);
        AddIf(warnings, lot.Free, TaxWarnings.FreeShares);
        AddIf(warnings, country is null, TaxWarnings.NoCountry);
        AddIf(warnings, lot.PurchaseDate is { } bought && lot.Sale.Date.DayNumber - bought.DayNumber < ShortHoldingDays, TaxWarnings.UnderYear);
        return new TaxSaleOutput(lot.Sale.Id, holding.Id, holding.Ticker, holding.Name, isin, country, TaxCountries.NumberOf(country),
            holding.TaxCode ?? SecurityFacts.TaxCodeOf(isin, holding.Ticker, holding.Name, holding.ClassKey), holding.TaxListed ?? true,
            country == TaxCountries.Portugal, lot.Quantity, lot.Sale.Date, lot.SaleValue, lot.PurchaseDate, lot.PurchaseValue, lot.Expenses, lot.Gain,
            warnings, Edited(holding.TaxCountry, holding.TaxCode, holding.TaxListed));
    }

    private static TaxDividendOutput Dividend(BrokerActivity dividend, Asset broker, List<Holding> holdings)
    {
        var holding = holdings.Find(h => dividend.Isin is not null && h.Isin == dividend.Isin)
                      ?? holdings.Find(h => string.Equals(h.Ticker, dividend.Ticker, StringComparison.OrdinalIgnoreCase));
        var isin = dividend.Isin ?? holding?.Isin;
        var country = dividend.TaxCountry ?? holding?.TaxCountry ?? SecurityFacts.CountryOf(isin, dividend.Ticker);
        var domestic = country == TaxCountries.Portugal;
        var withheldHere = dividend.PortugueseTax > 0m || broker.BrokerCountry == TaxCountries.Portugal;
        var warnings = new List<string>();
        AddIf(warnings, country is null, TaxWarnings.NoCountry);
        AddIf(warnings, dividend.GrossAmount is null, TaxWarnings.NoGross);
        AddIf(warnings, dividend.ForeignTax is null && !domestic, TaxWarnings.NoTax);
        return new TaxDividendOutput(dividend.Id, dividend.Date, dividend.Ticker ?? holding?.Ticker ?? string.Empty,
            dividend.Name ?? holding?.Name ?? string.Empty, isin, country, TaxCountries.NumberOf(country),
            dividend.TaxCode ?? (withheldHere ? TaxCodes.DividendWithheldInPortugal : TaxCodes.Dividend), domestic, dividend.Amount,
            dividend.GrossAmount, dividend.ForeignTax, dividend.TaxNote, dividend.PortugueseTax, dividend.PayerTaxId, warnings,
            Edited(dividend.TaxCountry, dividend.TaxCode, null));
    }

    private static List<string> Edited(string? country, string? code, bool? listed)
    {
        var edited = new List<string>();
        AddIf(edited, country is not null, "country");
        AddIf(edited, code is not null, "code");
        AddIf(edited, listed is not null, "listed");
        return edited;
    }

    private static void AddIf(List<string> warnings, bool condition, string warning)
    {
        if (condition)
        {
            warnings.Add(warning);
        }
    }

    private static bool SameSecurity(Holding a, Holding b)
        => a.Isin is not null && b.Isin is not null ? a.Isin == b.Isin : string.Equals(a.Ticker, b.Ticker, StringComparison.OrdinalIgnoreCase);

    // ==============================|| HELPERS ||============================== //

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private async Task<bool> CanEditAsync(Guid accountId, CancellationToken cancellationToken)
        => await accounts.GetAccessAsync(accountId, cancellationToken) is { IsMember: true, CanEdit: true };

    private async Task<ApplicationResult<object?>> SaveAsync(DomainResult result, CancellationToken cancellationToken)
    {
        if (result.IsFailure)
        {
            return ApplicationResult<object?>.Failure(result.Errors.Select(e => new ErrorModel((int)e.Error, e.Message, e.FieldName)).ToList());
        }

        await repository.SaveChangesAsync(cancellationToken);
        return ApplicationResult<object?>.Success(Data: new object());
    }

    private static ApplicationResult<T?> Forbidden<T>() where T : class
        => ApplicationResult<T?>.Failure([new ErrorModel((int)AssetErrorCode.Forbidden, "Forbidden", "accountId")]);

    private static ApplicationResult<object?> NotFound()
        => ApplicationResult<object?>.Failure([new ErrorModel((int)AssetErrorCode.EntryNotFound, "Not found.", "id")]);
}
