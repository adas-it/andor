using Andor.Assets.Application.Import;

namespace Andor.Assets.Application.Tax;

/// <summary>The texts of the tax workbook, in the language of the person.</summary>
public sealed record TaxSummaryTexts(
    string Lang,
    string FileName,
    string Title,
    string Notice,
    string SalesSheet,
    string DividendsSheet,
    string PaymentsSheet,
    string DomesticSheet,
    string ReviewSheet,
    string Total,
    string Yes,
    string No,
    string Broker,
    string Asset,
    string Country,
    string CountryCode,
    string Code,
    string SaleYear,
    string SaleMonth,
    string SaleDay,
    string SaleValue,
    string BuyYear,
    string BuyMonth,
    string BuyDay,
    string BuyValue,
    string Expenses,
    string ForeignTax,
    string Counterparty,
    string Listed,
    string Gain,
    string Quantity,
    string Date,
    string Kind,
    string Net,
    string Gross,
    string PortugueseTax,
    string Payer,
    string Problem,
    string Sale,
    string Dividend,
    string LeftOut,
    IReadOnlyDictionary<string, string> Warnings)
{
    public static TaxSummaryTexts For(string? lang)
    {
        var index = (lang ?? string.Empty).ToLowerInvariant() switch
        {
            var l when l.StartsWith("en", StringComparison.Ordinal) => 1,
            var l when l.StartsWith("es", StringComparison.Ordinal) => 2,
            _ => 0,
        };
        string T(string pt, string en, string es) => index switch { 1 => en, 2 => es, _ => pt };

        return new TaxSummaryTexts(
            T("pt-BR", "en", "es"),
            T("resumo-irs", "irs-summary", "resumen-irs"),
            T("Resumo para o IRS", "Summary for the Portuguese IRS", "Resumen para el IRS de Portugal"),
            T("Este resumo é uma ajuda para organizar os seus dados. Não é um documento oficial, nem contabilidade, nem aconselhamento fiscal. " +
              "Confira os valores com os documentos da sua corretora e, em caso de dúvida, fale com um contabilista certificado.",
              "This summary helps you organize your data. It is not an official document, accounting or tax advice. " +
              "Check the values against your broker's documents and, if in doubt, talk to a certified accountant.",
              "Este resumen es una ayuda para organizar tus datos. No es un documento oficial, ni contabilidad, ni asesoramiento fiscal. " +
              "Comprueba los valores con los documentos de tu bróker y, en caso de duda, habla con un contable certificado."),
            T("Vendas (J 9.2A)", "Sales (J 9.2A)", "Ventas (J 9.2A)"),
            T("Dividendos (J 8A)", "Dividends (J 8A)", "Dividendos (J 8A)"),
            T("Pagamentos de dividendos", "Dividend payments", "Pagos de dividendos"),
            T("Portugueses", "Portuguese securities", "Portugueses"),
            T("Por conferir", "To check", "Por revisar"),
            T("Total", "Total", "Total"),
            T("Sim", "Yes", "Sí"),
            T("Não", "No", "No"),
            T("Corretora", "Broker", "Bróker"),
            T("Ativo", "Asset", "Activo"),
            T("País da fonte", "Source country", "País de la fuente"),
            T("Código do país (Tabela X)", "Country code (Tabela X)", "Código del país (Tabela X)"),
            T("Código", "Code", "Código"),
            T("Realização: ano", "Sale: year", "Venta: año"),
            T("Realização: mês", "Sale: month", "Venta: mes"),
            T("Realização: dia", "Sale: day", "Venta: día"),
            T("Realização: valor", "Sale: value", "Venta: valor"),
            T("Aquisição: ano", "Purchase: year", "Compra: año"),
            T("Aquisição: mês", "Purchase: month", "Compra: mes"),
            T("Aquisição: dia", "Purchase: day", "Compra: día"),
            T("Aquisição: valor", "Purchase: value", "Compra: valor"),
            T("Despesas e encargos", "Expenses", "Gastos"),
            T("Imposto pago no estrangeiro", "Tax paid abroad", "Impuesto pagado en el extranjero"),
            T("País da contraparte", "Counterparty country", "País de la contraparte"),
            T("Admitido à negociação", "Admitted to trading", "Admitido a negociación"),
            T("Ganho (conferência)", "Gain (for checking)", "Ganancia (para comprobar)"),
            T("Quantidade", "Quantity", "Cantidad"),
            T("Data", "Date", "Fecha"),
            T("Tipo", "Type", "Tipo"),
            T("Valor recebido", "Amount received", "Importe recibido"),
            T("Rendimento bruto", "Gross income", "Rendimiento bruto"),
            T("Imposto retido em Portugal", "Tax withheld in Portugal", "Impuesto retenido en Portugal"),
            T("NIF de quem reteve", "Tax number of who withheld it", "NIF de quien retuvo"),
            T("O que conferir", "What to check", "Qué revisar"),
            T("Venda", "Sale", "Venta"),
            T("Dividendo", "Dividend", "Dividendo"),
            T("Fora das outras folhas", "Left out of the other sheets", "Fuera de las otras hojas"),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [TaxWarnings.MissingPurchase] = T("Falta a compra", "The purchase is missing", "Falta la compra"),
                [TaxWarnings.FreeShares] = T("Ações recebidas sem custo: confirme o valor de aquisição", "Shares received at no cost: check the purchase value",
                    "Acciones recibidas sin coste: confirma el valor de compra"),
                [TaxWarnings.NoCountry] = T("Falta o país", "The country is missing", "Falta el país"),
                [TaxWarnings.UnderYear] = T("Vendido em menos de 365 dias: o englobamento pode ser obrigatório", "Sold within 365 days: aggregation may be mandatory",
                    "Vendido en menos de 365 días: la agregación puede ser obligatoria"),
                [TaxWarnings.NoGross] = T("Falta o valor bruto", "The gross amount is missing", "Falta el importe bruto"),
                [TaxWarnings.NoTax] = T("Falta o imposto retido no estrangeiro", "The tax withheld abroad is missing", "Falta el impuesto retenido en el extranjero"),
                [TaxWarnings.NoBrokerCountry] = T("Falta o país da corretora", "The broker's country is missing", "Falta el país del bróker"),
                [TaxWarnings.OtherCurrency] = T("Corretora que não está em euros: não entra neste resumo", "Broker not in euros: not part of this summary",
                    "Bróker que no está en euros: no entra en este resumen"),
                [TaxWarnings.Interest] = T("Também recebeu juros: declare-os à parte", "It also paid interest: declare it separately",
                    "También pagó intereses: decláralos aparte"),
            });
    }
}

public static class TaxWarnings
{
    public const string MissingPurchase = "missing-purchase";
    public const string FreeShares = "free-shares";
    public const string NoCountry = "no-country";
    public const string UnderYear = "under-year";
    public const string NoGross = "no-gross";
    public const string NoTax = "no-tax";
    public const string NoBrokerCountry = "no-broker-country";
    public const string OtherCurrency = "other-currency";
    public const string Interest = "interest";
}

public interface ITaxWorkbookWriter
{
    BrokerTemplateFile Write(TaxSummaryTexts texts, Contracts.TaxSummaryOutput summary);
}
