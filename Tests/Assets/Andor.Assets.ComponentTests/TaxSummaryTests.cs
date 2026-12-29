using Andor.Assets.Application;
using Andor.Assets.Application.Import;
using Andor.Assets.Application.Tax;
using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Assets.Infrastructure;
using Andor.Assets.RestApi;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Assets.ComponentTests;

/// <summary>All data here is invented; the ISINs are public.</summary>
public sealed class TaxSummaryTests
{
    private const string Apple = "US0378331005";
    private static readonly DateTime Now = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly CancellationToken None = CancellationToken.None;

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private sealed class World : IAsyncDisposable
    {
        public Guid AccountId { get; } = Guid.NewGuid();
        public Asset Broker { get; }
        public AssetsContext Context { get; } = new(new DbContextOptionsBuilder<AssetsContext>().UseInMemoryDatabase($"tax-{Guid.NewGuid()}").Options);
        public TaxSummaryService Service { get; }
        public Mock<IAccountsGateway> Accounts { get; } = new();

        public World(bool canView = true, bool canEdit = true)
        {
            _ = Accounts.Setup(a => a.GetAccessAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PlanningAccess(true, canView, canEdit, Guid.NewGuid(), "EUR", null));
            Broker = AddBroker("Example Broker", null);
            Service = new TaxSummaryService(new TaxSummaryRepository(Context), new BrokerRepository(Context), new SecurityRepository(Context),
                Accounts.Object, new TaxWorkbookWriter(), new FixedClock());
        }

        public Asset AddBroker(string name, string? currency)
        {
            var (_, broker) = Asset.Create(AccountId,
                new AssetDetails(name, AssetType.Investment, null, 0m, new DateOnly(2026, 1, 1), null, AssetLiquidity.Daily, name, null, null, false, null, null, null, null, Currency: currency),
                Now);
            _ = Context.Assets.Add(broker!);
            _ = Context.SaveChanges();
            return broker!;
        }

        public Holding Hold(string ticker, string? isin, Asset? broker, params HoldingTrade[] trades)
        {
            var (_, holding) = Holding.Create((broker ?? Broker).Id, AccountId, null, ticker, ticker, HoldingClasses.Stocks, 0m, null, Now);
            holding!.SetIsin(isin, Now);
            _ = Context.Holdings.Add(holding);
            foreach (var t in trades)
            {
                _ = Context.HoldingTrades.Add(Trade(t.Kind, t.Date.ToString("O"), t.Quantity, t.Price, t.Fees, holding.Id, AccountId));
            }

            _ = Context.SaveChanges();
            Context.ChangeTracker.Clear();
            return holding;
        }

        public BrokerActivity Income(BrokerActivityKind kind, string date, decimal amount, string? ticker, string? isin = null)
        {
            var (_, activity) = BrokerActivity.Create(Broker.Id, AccountId, Guid.NewGuid(), kind, DateOnly.Parse(date), amount, ticker, null,
                Guid.NewGuid().ToString(), Now);
            activity!.SetIsin(isin);
            _ = Context.BrokerActivities.Add(activity);
            _ = Context.SaveChanges();
            Context.ChangeTracker.Clear();
            return activity;
        }

        public async Task<TaxSummaryOutput> GetAsync(int? year = null)
        {
            Context.ChangeTracker.Clear();
            return (await Service.GetAsync(AccountId, year, None)).Data!;
        }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private static HoldingTrade Trade(HoldingTradeKind kind, string date, decimal quantity, decimal price, decimal fees = 0m,
        Guid? holdingId = null, Guid? accountId = null)
    {
        var (_, trade) = HoldingTrade.Create(holdingId ?? Guid.NewGuid(), accountId ?? Guid.NewGuid(), kind, DateOnly.Parse(date), quantity, price, Now);
        trade!.SetImport(Guid.NewGuid(), Guid.NewGuid().ToString(), null, fees, null);
        return trade;
    }

    private static HoldingTrade Buy(string date, decimal quantity, decimal price, decimal fees = 0m) => Trade(HoldingTradeKind.Buy, date, quantity, price, fees);

    private static HoldingTrade Sell(string date, decimal quantity, decimal price, decimal fees = 0m) => Trade(HoldingTradeKind.Sell, date, quantity, price, fees);

    private static int ErrorOf<T>(Andor.Foundation.Contracts.Results.ApplicationResult<T> result) where T : class? => Assert.Single(result.Errors).Code;

    [Fact]
    public async Task Oldest_shares_are_sold_first_and_the_pieces_add_up()
    {
        await using var world = new World();
        _ = world.Hold("AAPL", Apple, null,
            Buy("2024-01-10", 3m, 10m, 1m), Buy("2025-06-10", 5m, 20m, 2m), Sell("2025-12-01", 1m, 30m), Sell("2026-03-01", 4m, 40m, 1m));

        var sales = (await world.GetAsync(2026)).Brokers.Single().Sales;

        sales.Select(s => (s.PurchaseDate, s.Quantity, s.SaleValue, s.PurchaseValue, s.Expenses, s.Gain)).Should().Equal(
            (new DateOnly(2024, 1, 10), 2m, 80m, 20m, 1.17m, 58.83m),
            (new DateOnly(2025, 6, 10), 2m, 80m, 40m, 1.30m, 38.70m));
        sales.Should().OnlyContain(s => s.Country == "US" && s.CountryNumber == 840 && s.Code == "G01" && s.Listed && !s.Domestic);
        sales.Select(s => string.Join(",", s.Warnings)).Should().Equal("", "under-year");
    }

    [Fact]
    public void Fractions_split_without_losing_a_cent()
    {
        var lots = SaleLots.Of([Buy("2025-01-01", 1m, 10m, 0.10m), Sell("2026-01-01", 0.33333333m, 11m), Sell("2026-01-02", 0.33333333m, 11m),
            Sell("2026-01-03", 0.33333334m, 11m)]);

        lots.Should().HaveCount(3);
        lots.Sum(l => l.PurchaseValue).Should().Be(10m);
        lots.Sum(l => l.Expenses).Should().Be(0.10m);
    }

    [Fact]
    public void Split_changes_the_shares_and_not_the_cost()
    {
        var holding = Guid.NewGuid();
        HoldingTrade Of(HoldingTradeKind kind, string date, decimal quantity, decimal price)
            => HoldingTrade.Create(holding, Guid.NewGuid(), kind, DateOnly.Parse(date), quantity, price, Now).Item2!;

        var lots = SaleLots.Of([Of(HoldingTradeKind.Buy, "2024-01-01", 1m, 100m), Of(HoldingTradeKind.Buy, "2024-02-01", 1m, 200m),
            Of(HoldingTradeKind.Split, "2024-03-01", 20m, 0m), Of(HoldingTradeKind.Sell, "2026-01-01", 15m, 30m)]);

        lots.Select(l => (l.Quantity, l.SaleValue, l.PurchaseValue)).Should().Equal((10m, 300m, 100m), (5m, 150m, 100m));
    }

    [Fact]
    public async Task Missing_purchase_free_shares_and_unknown_country_are_pointed_out()
    {
        await using var world = new World();
        _ = world.Hold("AAAA", null, null, Buy("2020-01-01", 1m, 0m), Sell("2026-02-01", 3m, 10m));

        var sales = (await world.GetAsync()).Brokers.Single().Sales;

        sales.Select(s => string.Join(",", s.Warnings)).Should().Equal("free-shares,no-country", "missing-purchase,no-country");
        sales[1].Should().BeEquivalentTo(new { Quantity = 2m, SaleValue = 20m, PurchaseDate = (DateOnly?)null, Gain = (decimal?)null });
    }

    [Fact]
    public async Task Each_broker_has_its_own_oldest_shares_and_other_currencies_stay_out()
    {
        await using var world = new World();
        var other = world.AddBroker("Second", "EUR");
        var dollars = world.AddBroker("Dollars", "USD");
        _ = world.Hold("AAPL", Apple, null, Buy("2020-01-01", 1m, 5m));
        _ = world.Hold("AAPL", Apple, other, Buy("2024-01-01", 1m, 9m), Sell("2026-01-01", 1m, 10m));
        _ = world.Hold("AAPL", Apple, dollars, Buy("2024-01-01", 1m, 9m), Sell("2026-01-01", 1m, 10m));

        var brokers = (await world.GetAsync()).Brokers;

        brokers.Select(b => (b.Name, b.Supported, b.Sales.Count)).Should().Equal(("Dollars", false, 0), ("Second", true, 1));
        brokers[1].Sales.Single().PurchaseValue.Should().Be(9m);
    }

    [Fact]
    public async Task Holdings_of_the_same_security_share_the_queue()
    {
        await using var world = new World();
        _ = world.Hold("AAPL", null, null, Buy("2020-01-01", 1m, 5m));
        _ = world.Hold("AAPL", Apple, null, Buy("2024-01-01", 1m, 9m), Sell("2026-01-01", 1m, 10m));

        (await world.GetAsync()).Brokers.Single().Sales.Single().PurchaseValue.Should().Be(5m);
    }

    [Fact]
    public async Task Correction_of_a_security_reaches_all_its_holdings_and_its_dividends()
    {
        await using var world = new World();
        var other = world.AddBroker("Second", null);
        var holding = world.Hold("AAAA", null, null, Buy("2024-01-01", 1m, 9m), Sell("2026-01-01", 1m, 10m));
        _ = world.Hold("AAAA", null, other, Buy("2024-01-01", 1m, 9m), Sell("2026-01-01", 1m, 10m));
        _ = world.Income(BrokerActivityKind.Dividend, "2026-02-01", 5m, "AAAA");

        (await world.Service.SetSecurityAsync(world.AccountId, holding.Id, new SetSecurityTaxInput("pt", "G20", false), None)).IsSuccess.Should().BeTrue();

        var summary = await world.GetAsync();
        summary.Brokers.SelectMany(b => b.Sales).Should().HaveCount(2).And.OnlyContain(s => s.Domestic && s.CountryNumber == 620 && s.Code == "G20" && !s.Listed);
        summary.Brokers[0].Sales[0].Edited.Should().Equal("country", "code", "listed");
        summary.Brokers.SelectMany(b => b.Dividends).Single().Should().BeEquivalentTo(new { Country = "PT", Edited = Array.Empty<string>() });
        ErrorOf(await world.Service.SetSecurityAsync(world.AccountId, holding.Id, new SetSecurityTaxInput("QQ"), None)).Should().Be((int)AssetErrorCode.InvalidTaxData);
        ErrorOf(await world.Service.SetSecurityAsync(world.AccountId, holding.Id, new SetSecurityTaxInput(null, "E11"), None)).Should().Be((int)AssetErrorCode.InvalidTaxData);
        ErrorOf(await world.Service.SetSecurityAsync(Guid.NewGuid(), holding.Id, new SetSecurityTaxInput("US"), None)).Should().Be((int)AssetErrorCode.EntryNotFound);
    }

    [Fact]
    public async Task Dividend_asks_for_what_is_missing_and_takes_what_is_typed()
    {
        await using var world = new World();
        var dividend = world.Income(BrokerActivityKind.Dividend, "2026-02-01", 8.5m, "AAPL", Apple);
        _ = world.Income(BrokerActivityKind.Interest, "2026-02-01", 1m, null);
        var before = (await world.GetAsync()).Brokers.Single();
        before.HasInterest.Should().BeTrue();
        before.Dividends.Single().Should().BeEquivalentTo(new { Country = "US", Code = "E11", Gross = (decimal?)null, Net = 8.5m });
        before.Dividends.Single().Warnings.Should().Equal("no-gross", "no-tax");

        (await world.Service.SetDividendAsync(world.AccountId, dividend.Id, new SetDividendTaxInput(12m, 1.5m, 2m, "123456789"), None)).IsSuccess.Should().BeTrue();

        (await world.GetAsync()).Brokers.Single().Dividends.Single().Should()
            .BeEquivalentTo(new { Code = "E10", Gross = 12m, ForeignTax = 1.5m, PortugueseTax = 2m, PayerTaxId = "123456789", Warnings = Array.Empty<string>() });
        foreach (var bad in new SetDividendTaxInput[] { new(ForeignTax: -1m), new(PayerTaxId: "12"), new(Country: "QQ"), new(Code: "G01") })
        {
            ErrorOf(await world.Service.SetDividendAsync(world.AccountId, dividend.Id, bad, None)).Should().Be((int)AssetErrorCode.InvalidTaxData);
        }

        ErrorOf(await world.Service.SetDividendAsync(Guid.NewGuid(), dividend.Id, new SetDividendTaxInput(1m), None)).Should().Be((int)AssetErrorCode.EntryNotFound);
    }

    [Fact]
    public async Task Broker_country_is_saved_and_a_portuguese_broker_suggests_e10()
    {
        await using var world = new World();
        _ = world.Income(BrokerActivityKind.Dividend, "2026-02-01", 8.5m, "AAPL", Apple);

        (await world.Service.SetBrokerCountryAsync(world.AccountId, world.Broker.Id, new SetBrokerCountryInput("PT"), None)).IsSuccess.Should().BeTrue();

        var broker = (await world.GetAsync()).Brokers.Single();
        broker.Should().BeEquivalentTo(new { Country = "PT", CountryNumber = 620 });
        broker.Dividends.Single().Code.Should().Be("E10");
        ErrorOf(await world.Service.SetBrokerCountryAsync(world.AccountId, world.Broker.Id, new SetBrokerCountryInput(""), None)).Should().Be((int)AssetErrorCode.InvalidTaxData);
        ErrorOf(await world.Service.SetBrokerCountryAsync(world.AccountId, Guid.NewGuid(), new SetBrokerCountryInput("PT"), None)).Should().Be((int)AssetErrorCode.EntryNotFound);
    }

    [Fact]
    public async Task Access_is_checked_on_every_call()
    {
        await using var viewer = new World(canEdit: false);
        (await viewer.Service.GetAsync(viewer.AccountId, null, None)).Data!.CanEdit.Should().BeFalse();
        ErrorOf(await viewer.Service.SetBrokerCountryAsync(viewer.AccountId, viewer.Broker.Id, new SetBrokerCountryInput("PT"), None)).Should().Be((int)AssetErrorCode.Forbidden);
        ErrorOf(await viewer.Service.SetSecurityAsync(viewer.AccountId, Guid.NewGuid(), new SetSecurityTaxInput(), None)).Should().Be((int)AssetErrorCode.Forbidden);
        ErrorOf(await viewer.Service.SetDividendAsync(viewer.AccountId, Guid.NewGuid(), new SetDividendTaxInput(), None)).Should().Be((int)AssetErrorCode.Forbidden);

        await using var outsider = new World(false, false);
        ErrorOf(await outsider.Service.GetAsync(outsider.AccountId, null, None)).Should().Be((int)AssetErrorCode.Forbidden);
        ErrorOf(await outsider.Service.FileAsync(outsider.AccountId, null, null, None)).Should().Be((int)AssetErrorCode.Forbidden);
        ErrorOf(await outsider.Service.FindSecuritiesAsync(outsider.AccountId, "A", None)).Should().Be((int)AssetErrorCode.Forbidden);
    }

    [Theory]
    [InlineData("pt-BR", "resumo-irs-2026.xlsx", "Este resumo")]
    [InlineData("en", "irs-summary-2026.xlsx", "This summary")]
    [InlineData("es", "resumen-irs-2026.xlsx", "Este resumen")]
    public async Task Workbook_has_the_notice_the_form_columns_and_what_to_check(string lang, string fileName, string notice)
    {
        await using var world = new World();
        _ = world.Hold("AAPL", Apple, null, Buy("2024-01-10", 1m, 10m), Sell("2026-03-01", 2m, 40m));
        _ = world.Hold("EDP", "PTEDP0AM0009", null, Buy("2024-01-10", 1m, 10m), Sell("2026-03-01", 1m, 12m));
        var paid = world.Income(BrokerActivityKind.Dividend, "2026-02-01", 8.5m, "AAPL", Apple);
        _ = world.Income(BrokerActivityKind.Dividend, "2026-03-01", 3m, "AAPL", Apple);
        _ = world.Income(BrokerActivityKind.Interest, "2026-03-01", 3m, null);
        _ = await world.Service.SetDividendAsync(world.AccountId, paid.Id, new SetDividendTaxInput(10m, 1.5m), None);

        var file = (await world.Service.FileAsync(world.AccountId, 2026, lang, None)).Data!;

        file.FileName.Should().Be(fileName);
        var texts = TaxSummaryTexts.For(lang);
        using var workbook = new XLWorkbook(new MemoryStream(file.Content));
        workbook.Worksheets.Should().OnlyContain(s => s.Cell(2, 1).GetString().StartsWith(notice));
        var sales = workbook.Worksheet(texts.SalesSheet);
        sales.Cell(5, 1).GetValue<int>().Should().Be(840);
        sales.Cell(5, 6).GetValue<decimal>().Should().Be(40m);
        sales.Cell(6, 6).FormulaA1.Should().Be("SUM(F5:F5)");
        sales.Cell(6, 6).GetValue<decimal>().Should().Be(40m, "the sale without a purchase is not in the total");
        var dividends = workbook.Worksheet(texts.DividendsSheet);
        dividends.Cell(5, 1).GetString().Should().Be("E11");
        dividends.Cell(5, 4).GetValue<decimal>().Should().Be(10m);
        workbook.Worksheet(texts.DomesticSheet).Cell(5, 1).GetValue<int>().Should().Be(620);
        workbook.Worksheet(texts.ReviewSheet).Column(5).CellsUsed().Select(c => c.GetString()).Should()
            .Contain([texts.Warnings[TaxWarnings.MissingPurchase], texts.Warnings[TaxWarnings.Interest], texts.Warnings[TaxWarnings.NoBrokerCountry]]);
    }

    [Theory]
    [InlineData(Apple, "AAPL", "Apple", null, "US", "G01")]
    [InlineData("IE00B4L5Y983", "IWDA", "World UCITS ETF", null, "IE", "G20")]
    [InlineData("BRALZRCTF006", "ALZR11", "ALZR", null, "BR", "G20")]
    [InlineData(null, "ALZR11", "ALZR", null, "BR", "G20")]
    [InlineData(null, "PETR4", "Petrobras", null, "BR", "G01")]
    [InlineData("BRAAPLBDR004", "AAPL34", "Apple", null, null, "G01")]
    [InlineData(null, "BOND", "Some bond", HoldingClasses.FixedIncome, null, "G10")]
    [InlineData(null, "REIT", "Some reit", HoldingClasses.RealEstateFunds, null, "G20")]
    public void Country_and_code_come_from_the_isin_the_ticker_and_the_name(string? isin, string ticker, string name, string? classKey, string? country, string code)
    {
        SecurityFacts.CountryOf(isin, ticker).Should().Be(country);
        SecurityFacts.TaxCodeOf(isin, ticker, name, classKey).Should().Be(code);
    }

    [Theory]
    [InlineData(Apple, true)]
    [InlineData("US0378331006", false)]
    [InlineData("us0378331005", false)]
    [InlineData("0378331005US", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Isin_is_checked_by_its_last_digit(string? isin, bool valid) => SecurityFacts.IsIsin(isin).Should().Be(valid);

    [Fact]
    public void Security_needs_a_real_ticker()
    {
        Security.From(Apple, "my shares!", null, Now).Should().BeNull();
        Security.From(Apple, "AVERYLONGTICKER", null, Now).Should().BeNull();
        TaxCountries.NumberOf("BR").Should().Be(76);
        TaxCountries.Normalize(" br ").Should().Be("BR");
        TaxCountries.Normalize("ZZ").Should().BeNull();
    }

    [Fact]
    public async Task Typed_holding_takes_a_valid_isin_only()
    {
        await using var world = new World();
        var service = new HoldingsService(new HoldingRepository(world.Context), new BrokerRepository(world.Context), world.Accounts.Object, new FixedClock());

        var created = (await service.CreateHoldingAsync(world.AccountId, world.Broker.Id, new CreateHoldingInput("AAPL", "Apple", HoldingClasses.Stocks), Guid.Empty, None)).Data!;
        var changed = await service.UpdateHoldingAsync(world.AccountId, world.Broker.Id, created.Id, new UpdateHoldingInput("AAPL", "Apple", HoldingClasses.Stocks, Isin: Apple.ToLowerInvariant()), Guid.Empty, None);

        changed.Data!.Isin.Should().Be(Apple);
        ErrorOf(await service.CreateHoldingAsync(world.AccountId, world.Broker.Id, new CreateHoldingInput("X", "X", HoldingClasses.Stocks, Isin: "US0378331006"), Guid.Empty, None))
            .Should().Be((int)AssetErrorCode.InvalidTaxData);
    }

    [Fact]
    public async Task Controller_answers_the_file_the_summary_and_the_list()
    {
        await using var world = new World();
        await new SecurityRepository(world.Context).AddMissingAsync([Security.From(Apple, "AAPL", "Apple", Now)!], None);
        await new SecurityRepository(world.Context).AddMissingAsync([Security.From(Apple, "AAPL", "Apple", Now)!], None);
        var controller = new TaxSummaryController(world.Service);

        (await controller.Download(world.AccountId, 2026, "en", None)).Should().BeOfType<FileContentResult>().Which.FileDownloadName.Should().Be("irs-summary-2026.xlsx");
        (await world.Service.FindSecuritiesAsync(world.AccountId, " aapl ", None)).Data.Should().Equal(new SecurityOutput(Apple, "AAPL", "US", "G01"));
        (await world.Service.FindSecuritiesAsync(world.AccountId, "", None)).Data.Should().BeEmpty();
        (await world.GetAsync(1800)).Should().BeEquivalentTo(new { Year = 2026, Years = Array.Empty<int>(), Brokers = Array.Empty<object>() });
        (await controller.Get(world.AccountId, null, None)).Should().BeOfType<OkObjectResult>();
        (await controller.Securities(world.AccountId, "AAPL", None)).Should().BeOfType<OkObjectResult>();
        (await controller.SetBrokerCountry(world.AccountId, world.Broker.Id, new SetBrokerCountryInput("IE"), None)).Should().NotBeNull();
        (await controller.SetSecurity(world.AccountId, Guid.NewGuid(), new SetSecurityTaxInput(), None)).Should().NotBeNull();
        (await controller.SetDividend(world.AccountId, Guid.NewGuid(), new SetDividendTaxInput(), None)).Should().NotBeNull();
    }
}
