namespace Andor.Assets.Application.Import;

/// <summary>The Lemven template of investments in one language. A filled template is recognized in any of the three.</summary>
public sealed record BrokerTemplateTexts(
    string Lang,
    string FileName,
    string DataSheet,
    string HelpSheet,
    string CsvSeparator,
    IReadOnlyDictionary<string, string> Columns,
    IReadOnlyDictionary<string, string> Kinds,
    string HelpTitle,
    string CurrencyLine,
    IReadOnlyDictionary<string, string> ColumnHelp,
    IReadOnlyDictionary<string, string> KindHelp,
    string ExamplesTitle,
    string InvalidKind)
{
    public const string ColDate = "date";
    public const string ColKind = "kind";
    public const string ColTicker = "ticker";
    public const string ColName = "name";
    public const string ColIsin = "isin";
    public const string ColQuantity = "quantity";
    public const string ColTotal = "total";
    public const string ColFees = "fees";
    public const string ColResult = "result";
    public const string ColGross = "gross";
    public const string ColTax = "tax";

    public static readonly IReadOnlyList<string> ColumnOrder =
        [ColDate, ColKind, ColTicker, ColName, ColIsin, ColQuantity, ColTotal, ColFees, ColResult, ColGross, ColTax];

    public static readonly IReadOnlyList<string> RequiredColumns = [ColDate, ColKind, ColTotal];

    /// <summary>Invented rows: kind, ticker, name, quantity, total, fees, result, gross, tax.</summary>
    public static readonly IReadOnlyList<(string Date, string Kind, string Ticker, string Name, decimal? Quantity, decimal Total, decimal? Fees, decimal? Result, decimal? Gross, decimal? Tax)> Examples =
    [
        ("2026-01-05", BrokerRowKinds.Deposit, "", "", null, 500m, null, null, null, null),
        ("2026-01-06", BrokerRowKinds.Buy, "EXMP", "Example Company", 10m, 201.50m, 1.50m, null, null, null),
        ("2026-03-10", BrokerRowKinds.Dividend, "EXMP", "Example Company", null, 3.20m, null, null, 4m, 0.80m),
        ("2026-05-20", BrokerRowKinds.Sell, "EXMP", "Example Company", 4m, 94.50m, 1.50m, 16m, null, null),
    ];

    public static BrokerTemplateTexts For(string? lang)
    {
        var primary = lang?.Split(',', ';')[0].Trim().ToLowerInvariant() ?? string.Empty;
        return primary.StartsWith("en", StringComparison.Ordinal) ? English
            : primary.StartsWith("es", StringComparison.Ordinal) ? Spanish
            : Portuguese;
    }

    /// <summary>One text per language, side by side: Portuguese, English, Spanish.</summary>
    private sealed record Text(string Pt, string En, string Es);

    private static readonly (string Key, Text Text)[] ColumnTexts =
    [
        (ColDate, new("Data", "Date", "Fecha")),
        (ColKind, new("Tipo", "Type", "Tipo")),
        (ColTicker, new("Código", "Ticker", "Código")),
        (ColName, new("Nome do ativo", "Asset name", "Nombre del activo")),
        (ColIsin, new("ISIN", "ISIN", "ISIN")),
        (ColQuantity, new("Quantidade", "Quantity", "Cantidad")),
        (ColTotal, new("Total com taxas", "Total with fees", "Total con comisiones")),
        (ColFees, new("Taxas", "Fees", "Comisiones")),
        (ColResult, new("Lucro da venda", "Sale profit", "Ganancia de la venta")),
        (ColGross, new("Dividendo bruto", "Gross dividend", "Dividendo bruto")),
        (ColTax, new("Imposto retido no estrangeiro", "Tax withheld abroad", "Impuesto retenido en el extranjero")),
    ];

    private static readonly (string Key, Text Text)[] KindTexts =
    [
        (BrokerRowKinds.Buy, new("Compra", "Buy", "Compra")),
        (BrokerRowKinds.Sell, new("Venda", "Sell", "Venta")),
        (BrokerRowKinds.Dividend, new("Dividendo", "Dividend", "Dividendo")),
        (BrokerRowKinds.Deposit, new("Depósito", "Deposit", "Depósito")),
        (BrokerRowKinds.Withdrawal, new("Retirada", "Withdrawal", "Retirada")),
        (BrokerRowKinds.Fee, new("Taxa", "Fee", "Comisión")),
        (BrokerRowKinds.Interest, new("Juros", "Interest", "Intereses")),
        (BrokerRowKinds.Bonus, new("Ações recebidas", "Shares received", "Acciones recibidas")),
        (BrokerRowKinds.Split, new("Divisão de ações", "Share split", "División de acciones")),
        (BrokerRowKinds.ReturnOfCapital, new("Devolução de capital", "Return of capital", "Devolución de capital")),
        (BrokerRowKinds.Adjustment, new("Ajuste", "Adjustment", "Ajuste")),
    ];

    private static readonly (string Key, Text Text)[] ColumnHelpTexts =
    [
        (ColDate, new("Obrigatória. dd/mm/aaaa.", "Required. dd/mm/yyyy or yyyy-mm-dd.", "Obligatoria. dd/mm/aaaa.")),
        (ColKind, new(
            "Obrigatório. Escolha um dos tipos da lista.",
            "Required. Pick one of the types in the list.",
            "Obligatorio. Elige uno de los tipos de la lista.")),
        (ColTicker, new(
            "Obrigatório em compras, vendas, divisões e ações recebidas.",
            "Required for buys, sells, splits and shares received.",
            "Obligatorio en compras, ventas, divisiones y acciones recibidas.")),
        (ColName, new("Opcional.", "Optional.", "Opcional.")),
        (ColIsin, new(
            "Opcional. Ajuda a reconhecer o mesmo ativo quando o código muda.",
            "Optional. Helps to recognize the same asset when its ticker changes.",
            "Opcional. Ayuda a reconocer el mismo activo cuando cambia el código.")),
        (ColQuantity, new(
            "Obrigatória em compras, vendas, divisões e ações recebidas. Aceita frações.",
            "Required for buys, sells, splits and shares received. Fractions are fine.",
            "Obligatoria en compras, ventas, divisiones y acciones recibidas. Admite fracciones.")),
        (ColTotal, new(
            "Obrigatório. O valor que saiu ou entrou na corretora, já com as taxas.",
            "Required. What left or entered the broker account, fees included.",
            "Obligatorio. Lo que salió o entró en el bróker, con las comisiones incluidas.")),
        (ColFees, new(
            "Opcional. A parte do total que foi taxa ou imposto.",
            "Optional. The part of the total that was a fee or a tax.",
            "Opcional. La parte del total que fue comisión o impuesto.")),
        (ColResult, new(
            "Opcional. O lucro da venda que a corretora informa, antes das taxas. Em branco, o Lemven calcula pelo preço médio.",
            "Optional. The profit the broker states for the sale, before fees. When empty, Lemven uses the average price.",
            "Opcional. La ganancia que indica el bróker, antes de comisiones. En blanco, Lemven la calcula con el precio medio.")),
        (ColGross, new(
            "Opcional, só em dividendos. O valor antes do imposto retido no estrangeiro.",
            "Optional, dividends only. The amount before the tax withheld abroad.",
            "Opcional, solo en dividendos. El importe antes del impuesto retenido en el extranjero.")),
        (ColTax, new(
            "Opcional, só em dividendos. Use 0 quando não houve imposto.",
            "Optional, dividends only. Use 0 when there was no tax.",
            "Opcional, solo en dividendos. Usa 0 cuando no hubo impuesto.")),
    ];

    private static readonly (string Key, Text Text)[] KindHelpTexts =
    [
        (BrokerRowKinds.Split, new(
            "Em Quantidade, informe com quantas ações você ficou depois da divisão.",
            "In Quantity, enter how many shares you had after the split.",
            "En Cantidad, indica cuántas acciones tenías después de la división.")),
        (BrokerRowKinds.Bonus, new(
            "Ações que a empresa deu sem custo.",
            "Shares the company gave at no cost.",
            "Acciones que la empresa entregó sin coste.")),
        (BrokerRowKinds.Adjustment, new(
            "Correção da corretora. Use valor negativo quando o dinheiro saiu.",
            "A correction by the broker. Use a negative amount when money left.",
            "Corrección del bróker. Usa un valor negativo cuando salió dinero.")),
    ];

    public static readonly BrokerTemplateTexts Portuguese = Of(t => t.Pt, "pt-BR", "lemven-modelo-investimentos-pt-BR", "Investimentos", "Instruções", ";",
        "Como preencher", "Todos os valores em {0}, a moeda desta corretora.",
        "Exemplos inventados (não são importados)", "Escolha um tipo da lista.");

    public static readonly BrokerTemplateTexts English = Of(t => t.En, "en", "lemven-template-investments-en", "Investments", "Instructions", ",",
        "How to fill it in", "All amounts in {0}, the currency of this broker.",
        "Invented examples (not imported)", "Pick a type from the list.");

    public static readonly BrokerTemplateTexts Spanish = Of(t => t.Es, "es", "lemven-plantilla-inversiones-es", "Inversiones", "Instrucciones", ";",
        "Cómo rellenarla", "Todos los valores en {0}, la moneda de este bróker.",
        "Ejemplos inventados (no se importan)", "Elige un tipo de la lista.");

    public static readonly IReadOnlyList<BrokerTemplateTexts> All = [Portuguese, English, Spanish];

    private static BrokerTemplateTexts Of(Func<Text, string> pick, string lang, string fileName, string dataSheet, string helpSheet, string separator,
        string helpTitle, string currencyLine, string examplesTitle, string invalidKind)
    {
        Dictionary<string, string> In((string Key, Text Text)[] texts) => texts.ToDictionary(t => t.Key, t => pick(t.Text));

        return new BrokerTemplateTexts(lang, fileName, dataSheet, helpSheet, separator, In(ColumnTexts), In(KindTexts), helpTitle, currencyLine,
            In(ColumnHelpTexts), In(KindHelpTexts), examplesTitle, invalidKind);
    }
}
