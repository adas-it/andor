using System.Globalization;
using System.Net;
using System.Text;
using Andor.Assets.Application;
using Andor.Assets.Application.Import;
using Andor.Assets.Contracts;
using Andor.Assets.Domain;
using Andor.Assets.Infrastructure;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Andor.Assets.ComponentTests;

/// <summary>All data here is invented.</summary>
public sealed class BrokerImportTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly CancellationToken None = CancellationToken.None;

    private const string BrokerCsv = """
        Action,Time,ISIN,Ticker,Name,Notes,ID,No. of shares,Price / share,Currency (Price / share),Exchange rate,Result,Total,Currency (Total),Conversion fee,Currency (Conversion fee)
        Deposit,2026-01-02 09:00:00,,,,"Transfer from ZZ00 1111 2222 3333 4444 5",D1,,,,,,1000.00,EUR,,
        Market buy,2026-01-05 10:00:00,XX0000000019,AAAA,Example One,,T1,2.5000000000,100.00,USD,1.25,,200.30,EUR,0.30,EUR
        Limit buy,2026-01-06 10:00:00,XX0000000027,BBBB,Example Two,,T2,10.0000000000,500.00,GBX,1.00,,50.00,EUR,,
        Dividend (Ordinary),2026-02-05 10:00:00,XX0000000019,AAAA,Example One,,,2.5000000000,0.50,USD,0.80,,1.00,EUR,,
        Market sell,2026-03-05 10:00:00,XX0000000019,AAAA,Example One,,T3,2.5000000000,125.00,USD,1.25,50.00,249.70,EUR,0.30,EUR
        Market sell,2026-04-06 10:00:00,XX0000000027,BBBB,Example Two,,T4,100.0000000000,60.00,GBX,1.00,10.00,60.00,EUR,,
        Currency conversion,2026-04-07 10:00:00,,,,,C1,,,,,,5.00,EUR,,
        """;

    private static readonly BrokerColumnMapping Mapping = new()
    {
        HeaderLine = 1, Kind = 0, Date = 1, Isin = 2, Ticker = 3, Name = 4, Id = 6, Quantity = 7, Price = 8, PriceCurrency = 9,
        ExchangeRate = 10, RateDivides = true, Result = 11, Totals = [new(12, 13)], Fees = [new(14, 15)], DateOrder = "ymd",
        Kinds =
        [
            new("Deposit", "deposit"), new("Market buy", "buy"), new("Limit buy", "buy"), new("Market sell", "sell"),
            new("Dividend (Ordinary)", "dividend"), new("Currency conversion", "ignore"),
        ],
    };

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private sealed class FakeAccounts(PlanningAccess access) : IAccountsGateway
    {
        public Task<PlanningAccess> GetAccessAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult(access);
        public Task<IReadOnlyDictionary<Guid, AssetMovementSummary>> GetAssetMovementsAsync(
            Guid accountId, int year, IReadOnlyList<(Guid AssetId, DateOnly ValueDate)> assets, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task<AccountsTransferResult?> CreateInvestmentTransferAsync(Guid accountId, Guid brokerId, string direction, decimal amount,
            DateOnly date, Guid? paymentMethodId, string? name, Guid transferId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task<AccountsTransferResult?> UpdateInvestmentTransferAsync(Guid accountId, Guid transferId, Guid brokerId, string direction,
            decimal amount, DateOnly date, Guid? paymentMethodId, string? name, CancellationToken cancellationToken)
            => throw new NotSupportedException();
        public Task<bool> DeleteInvestmentTransferAsync(Guid accountId, Guid transferId, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class FakeAllowance(AiAllowance? balance) : IAiAllowanceGateway
    {
        public List<bool> Charged { get; } = [];
        public Task<AiAllowance?> GetAsync(Guid accountId, CancellationToken cancellationToken) => Task.FromResult(balance);
        public Task RecordAsync(Guid accountId, AiTokenUse use, bool charged)
        {
            Charged.Add(charged);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAi : IBrokerFileAi
    {
        public bool IsConfigured { get; set; } = true;
        public BrokerColumnMapping? Columns { get; set; } = Mapping;
        public IReadOnlyList<BrokerDocumentRow>? Document { get; set; }
        public AssetExtractionStatus Status { get; set; } = AssetExtractionStatus.Ok;
        public List<string> Samples { get; } = [];

        public Task<BrokerAiResult<BrokerColumnMapping>> MapColumnsAsync(string tableSample, string currency, CancellationToken cancellationToken)
        {
            Samples.Add(tableSample);
            return Task.FromResult(new BrokerAiResult<BrokerColumnMapping>(Status, Columns, new AiTokenUse("m", 10, 5)));
        }

        public Task<BrokerAiResult<IReadOnlyList<BrokerDocumentRow>>> ReadDocumentAsync(BrokerFile file, string currency, CancellationToken cancellationToken)
            => Task.FromResult(new BrokerAiResult<IReadOnlyList<BrokerDocumentRow>>(Status, Document, new AiTokenUse("m", 10, 5)));
    }

    private sealed class World : IAsyncDisposable
    {
        public Guid AccountId { get; } = Guid.NewGuid();
        public Asset Broker { get; }
        public AssetsContext Context { get; } = new(new DbContextOptionsBuilder<AssetsContext>().UseInMemoryDatabase($"import-{Guid.NewGuid()}").Options);
        public FakeAi Ai { get; } = new();
        public FakeAllowance Allowance { get; }
        public BrokerImportService Service { get; }

        public World(PlanningAccess? access = null, AiAllowance? balance = null, bool noBalance = false)
        {
            Allowance = new FakeAllowance(noBalance ? null : balance ?? new AiAllowance(true, 2, 10));
            Broker = AddBroker("Example Broker");
            Service = new BrokerImportService(new BrokerImportRepository(Context), new HoldingRepository(Context), new BrokerRepository(Context),
                new FakeAccounts(access ?? new PlanningAccess(true, true, true, Guid.NewGuid(), "EUR", null)), Allowance,
                new BrokerTableReader(), new BrokerTemplateWriter(), Ai, new SecurityRepository(Context), new FixedClock());
        }

        public Asset AddBroker(string name)
        {
            var (_, broker) = Asset.Create(AccountId,
                new AssetDetails(name, AssetType.Investment, null, 0m, new DateOnly(2026, 1, 1), null, AssetLiquidity.Daily, name, null, null, false, null, null, null, null),
                Now);
            _ = Context.Assets.Add(broker!);
            _ = Context.SaveChanges();
            return broker!;
        }

        public async Task<BrokerImportPreviewOutput> PreviewAsync(string csv = BrokerCsv)
        {
            var result = await Service.PreviewAsync(AccountId, Broker.Id, [Csv(csv)], None);
            Assert.True(result.IsSuccess, string.Join(";", result.Errors.Select(e => e.Message)));
            return result.Data!;
        }

        public async Task<BrokerImportOutput> ConfirmAsync(IEnumerable<BrokerImportRow> rows, Guid? id = null)
        {
            var result = await Service.ConfirmAsync(AccountId, Broker.Id,
                new ConfirmBrokerImportInput(id ?? Guid.NewGuid(), ["file.csv"], rows.ToList()), Guid.NewGuid(), None);
            Assert.True(result.IsSuccess, string.Join(";", result.Errors.Select(e => e.Message)));
            return result.Data!;
        }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private static BrokerFile Csv(string text) => new("file.csv", "text/csv", Encoding.UTF8.GetBytes(text));

    private static int ErrorOf<T>(Andor.Foundation.Contracts.Results.ApplicationResult<T> result) where T : class?
        => Assert.Single(result.Errors).Code;

    [Fact]
    public async Task Broker_file_becomes_template_rows_and_a_missing_split_is_suggested()
    {
        await using var world = new World();

        var preview = await world.PreviewAsync();

        preview.Rows.Should().HaveCount(6).And.OnlyContain(r => r.Status == "new" && r.Errors.Count == 0);
        preview.Skipped.Should().ContainSingle().Which.Text.Should().Be("Currency conversion");
        var buy = preview.Rows.Single(r => r.Row.Key == "id:T1").Row;
        buy.Should().BeEquivalentTo(new { Kind = "buy", Quantity = 2.5m, Total = 200.30m, Fees = 0.30m, Ticker = "AAAA", Isin = "XX0000000019" });
        var split = preview.Splits.Should().ContainSingle().Subject;
        split.Ratio.Should().Be(10);
        split.QuantityBefore.Should().Be(10m);
        split.Row.Quantity.Should().Be(100m);
        preview.IncompleteTickers.Should().BeEmpty();
        preview.OpenPositions.Should().BeEmpty();
        preview.AiUsage.Should().Be(new BrokerImportAiUsage(3, 10));
        world.Allowance.Charged.Should().Equal(true);
        world.Context.HoldingTrades.Should().BeEmpty("a preview saves nothing");
    }

    [Fact]
    public async Task Sample_sent_to_the_ai_is_short_and_has_no_notes_or_account_numbers()
    {
        await using var world = new World();
        var many = BrokerCsv + "\n" + string.Join("\n", Enumerable.Range(0, 3000).Select(i =>
            $"Market buy,2026-05-05 10:00:00,XX0000000019,AAAA,Example One,ref 123456789012,N{i},1,1,EUR,1,,1.00,EUR,,"));

        _ = await world.PreviewAsync(many);

        var sample = Assert.Single(world.Ai.Samples);
        sample.Should().Contain("Market sell").And.Contain("Dividend (Ordinary)").And.Contain("XX0000000019");
        sample.Should().NotContain("1111").And.NotContain("Transfer from").And.NotContain("123456789012");
        sample.Length.Should().BeLessThan(6000);
    }

    [Theory]
    [InlineData("PT50 0002 0123 1234 5678 9015 4", "[hidden]")]
    [InlineData("someone@example.com", "[hidden]")]
    [InlineData("Conta 1234567890", "Conta [hidden]")]
    [InlineData("XX0000000019", "XX0000000019")]
    [InlineData("1234.5678901234", "1234.5678901234")]
    [InlineData("2026-01-05 10:00:00", "2026-01-05 10:00:00")]
    public void Private_values_are_hidden_in_any_column(string value, string shown)
        => TableSample.Of([new TableRow(1, [new TableCell("Header")]), new TableRow(2, [new TableCell(value)])])
            .Should().Contain($"2 => 0:{shown}");

    [Fact]
    public async Task Confirmed_rows_give_the_results_of_the_year_and_never_change_the_balance()
    {
        await using var world = new World();
        var preview = await world.PreviewAsync();

        var saved = await world.ConfirmAsync(preview.Rows.Select(r => r.Row).Concat(preview.Splits.Select(s => s.Row)));

        saved.TradesCount.Should().Be(5);
        saved.ActivitiesCount.Should().Be(2);
        var results = (await world.Service.ResultsAsync(world.AccountId, world.Broker.Id, None)).Data!;
        results.Years.Should().ContainSingle().Which.Should().Be(new BrokerYearResult(2026, 60m, 1m, 0m, 0.60m, 1000m, 0m));
        results.Imports.Should().ContainSingle().Which.Id.Should().Be(saved.Id);
        world.Context.Holdings.Include(h => h.Trades).Should().HaveCount(2).And.OnlyContain(h => h.ComputePosition().Quantity == 0m);
        world.Context.BrokerEntries.Should().BeEmpty();
        world.Context.Assets.Single().CurrentValue.Should().Be(0m);
    }

    [Fact]
    public async Task Computed_result_matches_the_reported_one_without_the_fees()
    {
        await using var world = new World();
        var preview = await world.PreviewAsync();
        // without the broker's own number: 2.5 shares bought at 80.00 and sold at 100.00
        _ = await world.ConfirmAsync(preview.Rows.Select(r => r.Row with { Result = null }).Concat(preview.Splits.Select(s => s.Row)));

        var results = (await world.Service.ResultsAsync(world.AccountId, world.Broker.Id, None)).Data!;

        results.Years.Single().SalesResult.Should().Be(60m);
    }

    [Fact]
    public async Task Same_file_again_saves_nothing_and_undo_removes_everything()
    {
        await using var world = new World();
        var rows = (await world.PreviewAsync()).Rows.Select(r => r.Row).ToList();
        var id = Guid.NewGuid();
        _ = await world.ConfirmAsync(rows, id);
        _ = await world.ConfirmAsync(rows, id); // the same confirmation, sent twice
        world.Context.HoldingTrades.Should().HaveCount(4);

        (await world.PreviewAsync()).Rows.Should().OnlyContain(r => r.Status == "imported");
        ErrorOf(await world.Service.ConfirmAsync(world.AccountId, world.Broker.Id, new ConfirmBrokerImportInput(Guid.NewGuid(), [], rows), Guid.NewGuid(), None))
            .Should().Be((int)AssetErrorCode.ImportNothingNew);

        (await world.Service.UndoAsync(world.AccountId, world.Broker.Id, id, None)).IsSuccess.Should().BeTrue();
        world.Context.HoldingTrades.Should().BeEmpty();
        world.Context.Holdings.Should().BeEmpty();
        world.Context.BrokerActivities.Should().BeEmpty();
        world.Context.BrokerImports.Should().BeEmpty();
    }

    [Fact]
    public async Task Undo_keeps_what_was_typed_by_hand_and_a_typed_trade_is_similar()
    {
        await using var world = new World();
        var (_, holding) = Holding.Create(world.Broker.Id, world.AccountId, null, "AAAA", "Mine", HoldingClasses.Stocks, 0m, null, Now);
        var (_, typed) = HoldingTrade.Create(holding!.Id, world.AccountId, HoldingTradeKind.Buy, new DateOnly(2026, 1, 5), 2.5m, 80m, Now);
        world.Context.AddRange(holding, typed!);
        _ = await world.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        var preview = await world.PreviewAsync();
        preview.Rows.Single(r => r.Row.Key == "id:T1").Status.Should().Be("similar");
        preview.Rows.Count(r => r.Status == "similar").Should().Be(1);

        var saved = await world.ConfirmAsync(preview.Rows.Where(r => r.Status == "new").Select(r => r.Row));
        world.Context.Holdings.Should().HaveCount(2, "the ticker matches the asset typed by hand");
        _ = await world.Service.UndoAsync(world.AccountId, world.Broker.Id, saved.Id, None);
        world.Context.Holdings.Single().Ticker.Should().Be("AAAA");
        world.Context.HoldingTrades.Single().Id.Should().Be(typed!.Id);
    }

    [Theory]
    [InlineData("pt-BR", "xlsx")]
    [InlineData("en", "xlsx")]
    [InlineData("es", "xlsx")]
    [InlineData("pt-BR", "csv")]
    [InlineData("en", "csv")]
    [InlineData("es", "csv")]
    public async Task Filled_template_is_read_without_the_ai(string lang, string format)
    {
        await using var world = new World();
        world.Ai.IsConfigured = false;
        var template = (await world.Service.TemplateAsync(world.AccountId, world.Broker.Id, lang, format, None)).Data!;
        template.FileName.Should().EndWith($".{format}");
        var texts = BrokerTemplateTexts.For(lang);
        byte[] content;
        if (format == "xlsx")
        {
            using var workbook = new XLWorkbook(new MemoryStream(template.Content));
            var sheet = workbook.Worksheet(texts.DataSheet);
            sheet.Cell(2, 1).Value = new DateTime(2026, 1, 5);
            sheet.Cell(2, 2).Value = texts.Kinds["buy"];
            sheet.Cell(2, 3).Value = "AAAA";
            sheet.Cell(2, 6).Value = 0.12345678;
            sheet.Cell(2, 7).Value = 10.5;
            sheet.Cell(2, 8).Value = 0.5;
            using var output = new MemoryStream();
            workbook.SaveAs(output);
            content = output.ToArray();
        }
        else
        {
            var comma = texts.CsvSeparator == ";";
            string N(string v) => comma ? v.Replace('.', ',') : v;
            var line = string.Join(texts.CsvSeparator, "05/01/2026", texts.Kinds["buy"], "AAAA", "", "", N("0.12345678"), N("10.50"), N("0.50"), "");
            content = [.. template.Content, .. Encoding.UTF8.GetBytes(line + "\r\n")];
        }

        var result = await world.Service.PreviewAsync(world.AccountId, world.Broker.Id, [new BrokerFile(template.FileName, template.ContentType, content)], None);

        result.IsSuccess.Should().BeTrue();
        result.Data!.Files.Single().Source.Should().Be("template");
        var row = result.Data.Rows.Should().ContainSingle().Subject;
        row.Errors.Should().BeEmpty();
        row.Row.Should().BeEquivalentTo(new { Kind = "buy", Date = new DateOnly(2026, 1, 5), Quantity = 0.12345678m, Total = 10.5m, Fees = 0.5m });
        world.Allowance.Charged.Should().BeEmpty();
    }

    [Fact]
    public async Task Template_rows_with_mistakes_say_which_field_to_correct()
    {
        await using var world = new World();
        var texts = BrokerTemplateTexts.English;
        var header = string.Join(",", BrokerTemplateTexts.ColumnOrder.Select(c => texts.Columns[c]));

        var preview = await world.PreviewAsync($"{header}\n05/01/2026,{texts.Kinds["buy"]},,,,,10,,\n99/99/2026,{texts.Kinds["deposit"]},,,,,10,,\n05/01/2026,???,,,,,10,,");

        preview.Rows.Select(r => string.Join(",", r.Errors)).Should().Equal("ticker,quantity", "date", "kind");
        world.Ai.Samples.Should().BeEmpty();
    }

    [Fact]
    public async Task Pdf_is_read_by_the_ai_and_another_currency_is_pointed_out()
    {
        await using var world = new World();
        world.Ai.Document =
        [
            new("buy", "2026-02-03", "10:00:00", "aaaa", "Example One", null, 2m, 20m, 1m, null, "EUR"),
            new("dividend", "2026-02-04", null, "AAAA", null, null, null, 3m, null, null, "USD"),
        ];

        var result = await world.Service.PreviewAsync(world.AccountId, world.Broker.Id,
            [new BrokerFile("s.pdf", "application/pdf", Encoding.ASCII.GetBytes("%PDF /Type /Page"))], None);

        result.Data!.Rows.Select(r => string.Join(",", r.Errors)).Should().Equal("", "currency");
        result.Data.OpenPositions.Should().ContainSingle().Which.Quantity.Should().Be(2m);
    }

    [Fact]
    public async Task Ai_failures_have_their_own_answer_and_unusable_readings_are_not_charged()
    {
        async Task<int> Code(World world)
        {
            await using (world)
            {
                return ErrorOf(await world.Service.PreviewAsync(world.AccountId, world.Broker.Id, [Csv(BrokerCsv)], None));
            }
        }

        (await Code(new World(noBalance: true))).Should().Be((int)AssetErrorCode.AiUnavailable);
        (await Code(new World(balance: new AiAllowance(false, 10, 10)))).Should().Be((int)AssetErrorCode.ImportAiQuota);
        var off = new World();
        off.Ai.IsConfigured = false;
        (await Code(off)).Should().Be((int)AssetErrorCode.AiNotConfigured);
        var down = new World();
        down.Ai.Status = AssetExtractionStatus.Unavailable;
        (await Code(down)).Should().Be((int)AssetErrorCode.AiUnavailable);
        down.Allowance.Charged.Should().Equal(false);
        var lost = new World();
        lost.Ai.Columns = new BrokerColumnMapping();
        (await Code(lost)).Should().Be((int)AssetErrorCode.ImportFileNotRecognized);
        lost.Allowance.Charged.Should().Equal(false);
    }

    private const string DividendCsv = """
        Action,Time,ISIN,Ticker,Name,Notes,ID,No. of shares,Price / share,Currency (Price / share),Exchange rate,Result,Total,Currency (Total),Conversion fee,Currency (Conversion fee),Tax,Tax currency,Gross
        Dividend (Ordinary),2026-02-05 10:00:00,XX0000000019,AAAA,Example One,,,2.5000000000,0.50,USD,0.80,,1.00,EUR,,,0.15,EUR,
        Dividend (Ordinary),2026-05-05 10:00:00,XX0000000019,AAAA,Example One,,,2.5000000000,0.50,USD,,,1.00,EUR,,,0.30,USD,
        Dividend (Ordinary),2026-08-05 10:00:00,XX0000000019,AAAA,Example One,,,2.5000000000,0.50,USD,2.00,,1.00,EUR,,,0.30,USD,1.40
        """;

    private static readonly BrokerColumnMapping DividendMapping = Mapping with { Taxes = [new(16, 17)], Gross = [new(18, null)] };

    [Fact]
    public async Task Dividend_brings_gross_and_tax_and_a_tax_without_a_rate_is_only_a_note()
    {
        await using var world = new World();
        world.Ai.Columns = DividendMapping;

        var rows = (await world.PreviewAsync(DividendCsv)).Rows.Select(r => r.Row).ToList();

        rows.Select(r => (r.Gross, r.Tax, r.TaxNote)).Should().Equal((null, 0.15m, null), (null, null, "0.30 USD"), (1.40m, 0.15m, null));
        _ = await world.ConfirmAsync(rows);
        world.Context.BrokerActivities.OrderBy(a => a.Date).ToList().Select(a => (a.GrossAmount, a.ForeignTax, a.TaxNote, a.Isin)).Should().Equal(
            (1.15m, 0.15m, null, "XX0000000019"), (null, null, "0.30 USD", "XX0000000019"), (1.40m, 0.15m, null, "XX0000000019"));
    }

    [Fact]
    public async Task Importing_again_completes_the_saved_dividend_once_and_keeps_what_was_typed()
    {
        await using var world = new World();
        _ = await world.ConfirmAsync((await world.PreviewAsync()).Rows.Select(r => r.Row));
        world.Ai.Columns = DividendMapping;
        var csv = string.Join("\n", DividendCsv.Split('\n').Take(2));

        var again = (await world.PreviewAsync(csv)).Rows.Single();
        again.Status.Should().Be("completes");
        var saved = await world.ConfirmAsync([again.Row]);

        saved.Should().BeEquivalentTo(new { TradesCount = 0, ActivitiesCount = 0, CompletedCount = 1 });
        world.Context.BrokerImports.Should().ContainSingle("completing a dividend is not a new import");
        world.Context.BrokerActivities.Single(a => a.Kind == BrokerActivityKind.Dividend).Should()
            .BeEquivalentTo(new { Amount = 1m, GrossAmount = 1.15m, ForeignTax = 0.15m });
        (await world.PreviewAsync(csv)).Rows.Single().Status.Should().Be("imported");
    }

    [Fact]
    public async Task Dividend_from_another_file_completes_the_saved_one_and_not_a_copy()
    {
        await using var world = new World();
        _ = await world.ConfirmAsync((await world.PreviewAsync()).Rows.Select(r => r.Row));
        world.Ai.Columns = DividendMapping;
        var line = DividendCsv.Split('\n').Take(2).Last();
        // the time is not the same, so the row has another identity; the second equal one is a different dividend
        var csv = DividendCsv.Split('\n')[0] + "\n" + line.Replace("10:00:00", "11:00:00") + "\n" + line.Replace("10:00:00", "12:00:00");

        var preview = await world.PreviewAsync(csv);

        preview.Rows.Select(r => r.Status).Should().Equal("completes", "new");
        var saved = await world.ConfirmAsync(preview.Rows.Select(r => r.Row));
        saved.Should().BeEquivalentTo(new { ActivitiesCount = 1, CompletedCount = 1 });
        world.Context.BrokerActivities.Count(a => a.Kind == BrokerActivityKind.Dividend).Should().Be(2);
    }

    [Fact]
    public async Task Template_downloaded_before_the_dividend_columns_is_still_read()
    {
        await using var world = new World();
        world.Ai.IsConfigured = false;
        var texts = BrokerTemplateTexts.English;
        var old = string.Join(",", BrokerTemplateTexts.ColumnOrder.Take(9).Select(c => texts.Columns[c]));
        var current = string.Join(",", BrokerTemplateTexts.ColumnOrder.Select(c => texts.Columns[c]));

        (await world.PreviewAsync($"{old}\n05/01/2026,{texts.Kinds["dividend"]},AAAA,,,,10,,")).Rows.Single().Row.Gross.Should().BeNull();
        (await world.PreviewAsync($"{current}\n05/01/2026,{texts.Kinds["dividend"]},AAAA,,,,10,,,12,2")).Rows.Single().Row
            .Should().BeEquivalentTo(new { Total = 10m, Gross = 12m, Tax = 2m });
    }

    [Fact]
    public async Task Import_adds_only_securities_with_a_real_isin_to_the_shared_list()
    {
        await using var world = new World();
        var row = new BrokerImportRow("k1", "buy", new DateOnly(2026, 1, 5), null, "aapl", "A name", "US0378331005", 1m, 10m, 0m);

        _ = await world.ConfirmAsync([row, row with { Key = "k2", Ticker = "NOPE", Isin = "XX0000000019" }, row with { Key = "k3" }]);

        world.Context.Securities.Should().ContainSingle().Which.Should()
            .BeEquivalentTo(new { Isin = "US0378331005", Ticker = "AAPL", Country = "US", TaxCode = "G01" });
    }

    [Fact]
    public async Task Access_is_checked_on_every_call()
    {
        await using var viewer = new World(new PlanningAccess(true, true, false, Guid.NewGuid(), "EUR", null));
        ErrorOf(await viewer.Service.PreviewAsync(viewer.AccountId, viewer.Broker.Id, [Csv(BrokerCsv)], None)).Should().Be((int)AssetErrorCode.Forbidden);
        ErrorOf(await viewer.Service.ConfirmAsync(viewer.AccountId, viewer.Broker.Id, new ConfirmBrokerImportInput(Guid.NewGuid(), [], []), Guid.Empty, None)).Should().Be((int)AssetErrorCode.Forbidden);
        ErrorOf(await viewer.Service.UndoAsync(viewer.AccountId, viewer.Broker.Id, Guid.NewGuid(), None)).Should().Be((int)AssetErrorCode.Forbidden);
        ErrorOf(await viewer.Service.DeleteActivityAsync(viewer.AccountId, viewer.Broker.Id, Guid.NewGuid(), None)).Should().Be((int)AssetErrorCode.Forbidden);
        (await viewer.Service.ResultsAsync(viewer.AccountId, viewer.Broker.Id, None)).IsSuccess.Should().BeTrue();

        await using var owner = new World();
        ErrorOf(await owner.Service.ResultsAsync(Guid.NewGuid(), owner.Broker.Id, None)).Should().Be((int)AssetErrorCode.AssetNotFound);
    }

    [Fact]
    public async Task Merge_moves_the_history_once_and_erasing_the_account_leaves_nothing()
    {
        await using var world = new World();
        var other = world.AddBroker("Other Broker");
        var rows = (await world.PreviewAsync()).Rows.Select(r => r.Row).ToList();
        _ = await world.ConfirmAsync(rows);
        var deposit = rows.Where(r => r.Kind == "deposit").ToList();
        (await world.Service.ConfirmAsync(world.AccountId, other.Id, new ConfirmBrokerImportInput(Guid.NewGuid(), [], deposit), Guid.NewGuid(), None))
            .IsSuccess.Should().BeTrue();

        await new HoldingRepository(world.Context).MoveBrokerHoldingsAsync(world.AccountId, world.Broker.Id, other.Id, null, Now, None);
        _ = await world.Context.SaveChangesAsync(TestContext.Current.CancellationToken);

        world.Context.BrokerActivities.Should().HaveCount(2).And.OnlyContain(a => a.BrokerId == other.Id);
        world.Context.BrokerImports.Should().HaveCount(2).And.OnlyContain(i => i.BrokerId == other.Id);

        await new AssetsDataEraser(world.Context, new InMemoryAssetAttachmentStorage()).EraseAsync(world.AccountId, None);
        world.Context.BrokerActivities.Should().BeEmpty();
        world.Context.BrokerImports.Should().BeEmpty();
        world.Context.HoldingTrades.Should().BeEmpty();
        world.Context.Holdings.Should().BeEmpty();
    }

    [Fact]
    public void Files_without_a_type_or_a_total_are_read_by_sign_price_and_exchange_rate()
    {
        var table = new BrokerTableReader().Read(Csv("Date;Symbol;Qty;Price;Cur;Rate;Fee\n03/02/2026;AAAA;-2;1.000,00;GBX;0,5;1,00\n04/02/2026;AAAA;3;10,00;EUR;;\n"))!;
        var mapping = new BrokerColumnMapping
        {
            HeaderLine = 1, Date = 0, Ticker = 1, Quantity = 2, Price = 3, PriceCurrency = 4, ExchangeRate = 5, RateDivides = true,
            Fees = [new(6, null)], DecimalSeparator = ",",
        };

        var rows = MappedRowsReader.Read(table, mapping, "EUR").Rows;

        // 1000 pence = 10 pounds, at 0.5 pounds per euro = 20 euros a share, minus the fee
        rows[0].Row.Should().BeEquivalentTo(new { Kind = "sell", Quantity = 2m, Total = 39m, Fees = 1m });
        rows[1].Row.Should().BeEquivalentTo(new { Kind = "buy", Quantity = 3m, Total = 30m, Fees = 0m });
        rows.Should().OnlyContain(r => r.Errors.Count == 0);
    }

    [Fact]
    public void Same_day_trades_without_time_do_not_oversell()
    {
        var holding = Guid.NewGuid();
        var day = new DateOnly(2026, 1, 5);
        var (_, sell) = HoldingTrade.Create(holding, Guid.NewGuid(), HoldingTradeKind.Sell, day, 1m, 12m, Now);
        var (_, buy) = HoldingTrade.Create(holding, Guid.NewGuid(), HoldingTradeKind.Buy, day, 1m, 10m, Now.AddMinutes(1));

        var position = Holding.ComputePosition([sell!, buy!], 0m);

        position.Oversold.Should().BeFalse();
        position.RealizedResult.Should().Be(2m);
    }

    private sealed class Answer(string text, string stop = "end_turn") : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            var json = System.Text.Json.JsonSerializer.Serialize(new
            {
                id = "msg", type = "message", role = "assistant", model = "claude-haiku-5-5", stop_reason = stop,
                content = new[] { new { type = "text", text } }, usage = new { input_tokens = 100, output_tokens = 20 },
            });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task Ai_call_reads_the_columns_and_a_cut_answer_is_not_used()
    {
        const string answer = """{"headerLine":1,"date":1,"kind":0,"totals":[{"column":12,"currency":13}],"fees":[{"column":14,"currency":null}],"rateDivides":true,"dateOrder":"ymd","decimalSeparator":".","totalIncludesFees":true,"kinds":[{"value":"Market buy","kind":"buy"}]}""";
        var options = Options.Create(new AssetAiOptions { ApiKey = "test" });
        var handler = new Answer(answer);
        var read = await new AnthropicBrokerFileAi(options, NullLogger<AnthropicBrokerFileAi>.Instance, new HttpClient(handler)).MapColumnsAsync("sample", "EUR", None);

        read.Status.Should().Be(AssetExtractionStatus.Ok);
        read.Use.Should().Be(new AiTokenUse("claude-haiku-5-5", 100, 20));
        read.Data!.Totals.Should().Equal(new BrokerAmountColumn(12, 13));
        read.Data.Kinds.Should().Equal(new BrokerKindMapping("Market buy", "buy"));
        handler.Body.Should().Contain("claude-haiku-5-5").And.Contain("trade-by-sign");

        var cut = await new AnthropicBrokerFileAi(options, NullLogger<AnthropicBrokerFileAi>.Instance, new HttpClient(new Answer(answer, "max_tokens")))
            .ReadDocumentAsync(new BrokerFile("a.png", "image/png", [1]), "EUR", None);
        cut.Status.Should().Be(AssetExtractionStatus.Unavailable);
        cut.Use.Should().NotBeNull();
        new AnthropicBrokerFileAi(Options.Create(new AssetAiOptions()), NullLogger<AnthropicBrokerFileAi>.Instance).IsConfigured.Should().BeFalse();
    }
}
