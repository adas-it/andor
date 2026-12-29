namespace Andor.Assets.Application.Import;

/// <summary>The Lareo template of investments in one language. A filled template is recognized in any of the three.</summary>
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

    public static readonly IReadOnlyList<string> ColumnOrder =
        [ColDate, ColKind, ColTicker, ColName, ColIsin, ColQuantity, ColTotal, ColFees, ColResult];

    public static readonly IReadOnlyList<string> RequiredColumns = [ColDate, ColKind, ColTotal];

    /// <summary>Invented rows: kind, ticker, name, quantity, total, fees, result.</summary>
    public static readonly IReadOnlyList<(string Date, string Kind, string Ticker, string Name, decimal? Quantity, decimal Total, decimal? Fees, decimal? Result)> Examples =
    [
        ("2026-01-05", BrokerRowKinds.Deposit, "", "", null, 500m, null, null),
        ("2026-01-06", BrokerRowKinds.Buy, "EXMP", "Example Company", 10m, 201.50m, 1.50m, null),
        ("2026-03-10", BrokerRowKinds.Dividend, "EXMP", "Example Company", null, 3.20m, null, null),
        ("2026-05-20", BrokerRowKinds.Sell, "EXMP", "Example Company", 4m, 94.50m, 1.50m, 16m),
    ];

    public static BrokerTemplateTexts For(string? lang)
    {
        var primary = lang?.Split(',', ';')[0].Trim().ToLowerInvariant() ?? string.Empty;
        return primary.StartsWith("en", StringComparison.Ordinal) ? English
            : primary.StartsWith("es", StringComparison.Ordinal) ? Spanish
            : Portuguese;
    }

    public static readonly BrokerTemplateTexts Portuguese = new(
        "pt-BR", "lareo-modelo-investimentos-pt-BR", "Investimentos", "Instruções", ";",
        new Dictionary<string, string>
        {
            [ColDate] = "Data",
            [ColKind] = "Tipo",
            [ColTicker] = "Código",
            [ColName] = "Nome do ativo",
            [ColIsin] = "ISIN",
            [ColQuantity] = "Quantidade",
            [ColTotal] = "Total com taxas",
            [ColFees] = "Taxas",
            [ColResult] = "Lucro da venda",
        },
        new Dictionary<string, string>
        {
            [BrokerRowKinds.Buy] = "Compra",
            [BrokerRowKinds.Sell] = "Venda",
            [BrokerRowKinds.Dividend] = "Dividendo",
            [BrokerRowKinds.Deposit] = "Depósito",
            [BrokerRowKinds.Withdrawal] = "Retirada",
            [BrokerRowKinds.Fee] = "Taxa",
            [BrokerRowKinds.Interest] = "Juros",
            [BrokerRowKinds.Bonus] = "Ações recebidas",
            [BrokerRowKinds.Split] = "Divisão de ações",
            [BrokerRowKinds.ReturnOfCapital] = "Devolução de capital",
            [BrokerRowKinds.Adjustment] = "Ajuste",
        },
        "Como preencher",
        "Todos os valores em {0}, a moeda desta corretora.",
        new Dictionary<string, string>
        {
            [ColDate] = "Obrigatória. dd/mm/aaaa.",
            [ColKind] = "Obrigatório. Escolha um dos tipos da lista.",
            [ColTicker] = "Obrigatório em compras, vendas, divisões e ações recebidas.",
            [ColName] = "Opcional.",
            [ColIsin] = "Opcional. Ajuda a reconhecer o mesmo ativo quando o código muda.",
            [ColQuantity] = "Obrigatória em compras, vendas, divisões e ações recebidas. Aceita frações.",
            [ColTotal] = "Obrigatório. O valor que saiu ou entrou na corretora, já com as taxas.",
            [ColFees] = "Opcional. A parte do total que foi taxa ou imposto.",
            [ColResult] = "Opcional. O lucro da venda que a corretora informa, antes das taxas. Em branco, o Lareo calcula pelo preço médio.",
        },
        new Dictionary<string, string>
        {
            [BrokerRowKinds.Split] = "Em Quantidade, informe com quantas ações você ficou depois da divisão.",
            [BrokerRowKinds.Bonus] = "Ações que a empresa deu sem custo.",
            [BrokerRowKinds.Adjustment] = "Correção da corretora. Use valor negativo quando o dinheiro saiu.",
        },
        "Exemplos inventados (não são importados)",
        "Escolha um tipo da lista.");

    public static readonly BrokerTemplateTexts English = new(
        "en", "lareo-template-investments-en", "Investments", "Instructions", ",",
        new Dictionary<string, string>
        {
            [ColDate] = "Date",
            [ColKind] = "Type",
            [ColTicker] = "Ticker",
            [ColName] = "Asset name",
            [ColIsin] = "ISIN",
            [ColQuantity] = "Quantity",
            [ColTotal] = "Total with fees",
            [ColFees] = "Fees",
            [ColResult] = "Sale profit",
        },
        new Dictionary<string, string>
        {
            [BrokerRowKinds.Buy] = "Buy",
            [BrokerRowKinds.Sell] = "Sell",
            [BrokerRowKinds.Dividend] = "Dividend",
            [BrokerRowKinds.Deposit] = "Deposit",
            [BrokerRowKinds.Withdrawal] = "Withdrawal",
            [BrokerRowKinds.Fee] = "Fee",
            [BrokerRowKinds.Interest] = "Interest",
            [BrokerRowKinds.Bonus] = "Shares received",
            [BrokerRowKinds.Split] = "Share split",
            [BrokerRowKinds.ReturnOfCapital] = "Return of capital",
            [BrokerRowKinds.Adjustment] = "Adjustment",
        },
        "How to fill it in",
        "All amounts in {0}, the currency of this broker.",
        new Dictionary<string, string>
        {
            [ColDate] = "Required. dd/mm/yyyy or yyyy-mm-dd.",
            [ColKind] = "Required. Pick one of the types in the list.",
            [ColTicker] = "Required for buys, sells, splits and shares received.",
            [ColName] = "Optional.",
            [ColIsin] = "Optional. Helps to recognize the same asset when its ticker changes.",
            [ColQuantity] = "Required for buys, sells, splits and shares received. Fractions are fine.",
            [ColTotal] = "Required. What left or entered the broker account, fees included.",
            [ColFees] = "Optional. The part of the total that was a fee or a tax.",
            [ColResult] = "Optional. The profit the broker states for the sale, before fees. When empty, Lareo uses the average price.",
        },
        new Dictionary<string, string>
        {
            [BrokerRowKinds.Split] = "In Quantity, enter how many shares you had after the split.",
            [BrokerRowKinds.Bonus] = "Shares the company gave at no cost.",
            [BrokerRowKinds.Adjustment] = "A correction by the broker. Use a negative amount when money left.",
        },
        "Invented examples (not imported)",
        "Pick a type from the list.");

    public static readonly BrokerTemplateTexts Spanish = new(
        "es", "lareo-plantilla-inversiones-es", "Inversiones", "Instrucciones", ";",
        new Dictionary<string, string>
        {
            [ColDate] = "Fecha",
            [ColKind] = "Tipo",
            [ColTicker] = "Código",
            [ColName] = "Nombre del activo",
            [ColIsin] = "ISIN",
            [ColQuantity] = "Cantidad",
            [ColTotal] = "Total con comisiones",
            [ColFees] = "Comisiones",
            [ColResult] = "Ganancia de la venta",
        },
        new Dictionary<string, string>
        {
            [BrokerRowKinds.Buy] = "Compra",
            [BrokerRowKinds.Sell] = "Venta",
            [BrokerRowKinds.Dividend] = "Dividendo",
            [BrokerRowKinds.Deposit] = "Depósito",
            [BrokerRowKinds.Withdrawal] = "Retirada",
            [BrokerRowKinds.Fee] = "Comisión",
            [BrokerRowKinds.Interest] = "Intereses",
            [BrokerRowKinds.Bonus] = "Acciones recibidas",
            [BrokerRowKinds.Split] = "División de acciones",
            [BrokerRowKinds.ReturnOfCapital] = "Devolución de capital",
            [BrokerRowKinds.Adjustment] = "Ajuste",
        },
        "Cómo rellenarla",
        "Todos los valores en {0}, la moneda de este bróker.",
        new Dictionary<string, string>
        {
            [ColDate] = "Obligatoria. dd/mm/aaaa.",
            [ColKind] = "Obligatorio. Elige uno de los tipos de la lista.",
            [ColTicker] = "Obligatorio en compras, ventas, divisiones y acciones recibidas.",
            [ColName] = "Opcional.",
            [ColIsin] = "Opcional. Ayuda a reconocer el mismo activo cuando cambia el código.",
            [ColQuantity] = "Obligatoria en compras, ventas, divisiones y acciones recibidas. Admite fracciones.",
            [ColTotal] = "Obligatorio. Lo que salió o entró en el bróker, con las comisiones incluidas.",
            [ColFees] = "Opcional. La parte del total que fue comisión o impuesto.",
            [ColResult] = "Opcional. La ganancia que indica el bróker, antes de comisiones. En blanco, Lareo la calcula con el precio medio.",
        },
        new Dictionary<string, string>
        {
            [BrokerRowKinds.Split] = "En Cantidad, indica cuántas acciones tenías después de la división.",
            [BrokerRowKinds.Bonus] = "Acciones que la empresa entregó sin coste.",
            [BrokerRowKinds.Adjustment] = "Corrección del bróker. Usa un valor negativo cuando salió dinero.",
        },
        "Ejemplos inventados (no se importan)",
        "Elige un tipo de la lista.");

    public static readonly IReadOnlyList<BrokerTemplateTexts> All = [Portuguese, English, Spanish];
}
