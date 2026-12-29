namespace Andor.Assets.Contracts;

/// <summary>
/// What was sold and received in a year, arranged as Portugal's IRS asks for it. A help to organize the data, not an official document.
/// </summary>
/// <param name="Years">The years with sales or dividends, newest first.</param>
public sealed record TaxSummaryOutput(int Year, IReadOnlyList<int> Years, bool CanEdit, IReadOnlyList<TaxBrokerOutput> Brokers);

/// <param name="Country">Where the broker is (two letters): the counterparty of the sales. Null until the person says it.</param>
/// <param name="Supported">False when the broker is not in euros: its rows are left out.</param>
/// <param name="HasInterest">It also paid interest in the year, which is declared but is not part of this summary.</param>
public sealed record TaxBrokerOutput(
    Guid BrokerId,
    string Name,
    string Currency,
    string? Country,
    int? CountryNumber,
    bool Supported,
    bool HasInterest,
    IReadOnlyList<TaxSaleOutput> Sales,
    IReadOnlyList<TaxDividendOutput> Dividends);

/// <summary>A part of a sale and the purchase it came from, oldest first.</summary>
/// <param name="CountryNumber">Number of the country in the tax form (Tabela X).</param>
/// <param name="Domestic">Portuguese security: it goes to another part of the form (Anexo G).</param>
/// <param name="PurchaseDate">Null when the purchase is missing; then there is no value nor gain.</param>
/// <param name="Expenses">Fee of the sale and the matching part of the purchase fee.</param>
/// <param name="Warnings">missing-purchase, free-shares, no-country or under-year.</param>
/// <param name="Edited">What the person chose instead of the suggestion: country, code or listed.</param>
public sealed record TaxSaleOutput(
    Guid TradeId,
    Guid HoldingId,
    string Ticker,
    string Name,
    string? Isin,
    string? Country,
    int? CountryNumber,
    string Code,
    bool Listed,
    bool Domestic,
    decimal Quantity,
    DateOnly SaleDate,
    decimal SaleValue,
    DateOnly? PurchaseDate,
    decimal? PurchaseValue,
    decimal Expenses,
    decimal? Gain,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Edited);

/// <param name="Net">What entered the account.</param>
/// <param name="Gross">Before any tax. Null when neither the file nor the person said it.</param>
/// <param name="TaxNote">The tax as the file states it, in a currency that it does not convert.</param>
/// <param name="Warnings">no-country, no-gross or no-tax.</param>
/// <param name="Edited">What the person chose instead of the suggestion: country or code.</param>
public sealed record TaxDividendOutput(
    Guid ActivityId,
    DateOnly Date,
    string Ticker,
    string Name,
    string? Isin,
    string? Country,
    int? CountryNumber,
    string Code,
    bool Domestic,
    decimal Net,
    decimal? Gross,
    decimal? ForeignTax,
    string? TaxNote,
    decimal? PortugueseTax,
    string? PayerTaxId,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Edited);

public sealed record SetBrokerCountryInput(string Country);

/// <summary>Corrects a security in this account only, in every broker that has it. Null goes back to the suggestion.</summary>
public sealed record SetSecurityTaxInput(string? Country = null, string? Code = null, bool? Listed = null);

public sealed record SetDividendTaxInput(
    decimal? Gross = null,
    decimal? ForeignTax = null,
    decimal? PortugueseTax = null,
    string? PayerTaxId = null,
    string? Country = null,
    string? Code = null);

/// <summary>A security of the shared list. <paramref name="Code"/> is the suggested code of the tax form.</summary>
public sealed record SecurityOutput(string Isin, string Ticker, string? Country, string Code);
