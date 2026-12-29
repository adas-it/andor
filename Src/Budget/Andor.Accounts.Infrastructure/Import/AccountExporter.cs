using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Infrastructure.Context;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace Andor.Accounts.Infrastructure.Import;

/// <summary>
/// The account's data as .xlsx (spec avisos-limite §1d): sheet "Movimentos" with the columns of the import template (one
/// row per movement, one per line of a split movement, invoice payments marked), "Transferências" (card cash advances, which
/// the import ignores), "Categorias", "Orçamentos" and a note.
/// Split rows and invoice payments do not import back (the import accepts neither); the note says so.
/// </summary>
public sealed class AccountExporter(AccountsContext context) : IAccountExporter
{
    public async Task<byte[]> ExportAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var id = AccountId.Load(accountId);
        var texts = ImportTexts.Embedded["pt-BR"];
        var account = await context.Set<Account>().AsNoTracking()
            .Include(a => a.Currency)
            .Include(a => a.Categories).ThenInclude(c => c.Category)
            .Include($"{nameof(Account.SubCategories)}.{nameof(AccountSubCategory.SubCategory)}.{nameof(Domain.SubCategories.SubCategory.Category)}")
            .AsSplitQuery()
            .FirstAsync(a => a.Id == id, cancellationToken);
        var movements = await context.Set<FinancialMovement>().AsNoTracking()
            .Include(x => x.SubCategory!.Category)
            .Include(x => x.Lines).ThenInclude(x => x.SubCategory.Category)
            .Include(x => x.PaymentMethod)
            .AsSplitQuery()
            .Where(x => x.AccountId == id && !x.IsDeleted)
            .OrderBy(x => x.Date)
            .ToListAsync(cancellationToken);
        var budgets = await context.Set<AnnualBudget>().AsNoTracking().Include(b => b.Lines)
            .Where(b => b.AccountId == id).OrderBy(b => b.Year).ToListAsync(cancellationToken);

        using var book = new XLWorkbook();
        AddMovements(book, texts, movements.Where(x => !x.IsTransfer).ToList());
        AddTransfers(book, movements.Where(x => x.IsTransfer).ToList());
        AddCategories(book, texts, account);
        AddBudgets(book, account, budgets);
        AddReadMe(book, account);

        using var output = new MemoryStream();
        book.SaveAs(output);
        return output.ToArray();
    }

    private static void AddMovements(XLWorkbook book, ImportTexts texts, List<FinancialMovement> movements)
    {
        var sheet = book.AddWorksheet(texts.Sheets.Data);
        string Col(string key) => texts.Columns.GetValueOrDefault(key, key);
        var headers = ImportTexts.ColumnOrder.Select(Col).Append("Observação").ToArray();
        for (var c = 0; c < headers.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = headers[c];
            sheet.Cell(1, c + 1).Style.Font.Bold = true;
        }

        var row = 2;
        foreach (var m in movements)
        {
            var type = texts.Types[m.ResultType == MovementType.MoneyDeposit ? "income" : "expense"];
            var status = texts.Statuses[m.Status == MovementStatus.Accomplished ? "realized" : "planned"];
            var payment = m.PaymentMethod?.Name?.Value ?? string.Empty;
            var invoiceNote = m.IsInvoicePayment ? "Pagamento de fatura" : string.Empty;
            var parts = m.IsSplit
                ? m.Lines.OrderBy(l => l.Order).Select(l => (l.SubCategory, l.Value, l.Description, Note: "Dividido")).ToList()
                : [(m.SubCategory!, m.ResultValue, (string?)null, Note: invoiceNote)];
            foreach (var part in parts)
            {
                sheet.Cell(row, 1).Value = m.Date.Date;
                sheet.Cell(row, 1).Style.DateFormat.Format = "dd/mm/yyyy";
                sheet.Cell(row, 2).Value = m.Name;
                sheet.Cell(row, 3).Value = part.Value;
                sheet.Cell(row, 4).Value = type;
                sheet.Cell(row, 5).Value = part.Item1?.Category?.Name?.Value ?? string.Empty;
                sheet.Cell(row, 6).Value = part.Item1?.Name?.Value ?? string.Empty;
                sheet.Cell(row, 7).Value = payment;
                sheet.Cell(row, 8).Value = status;
                sheet.Cell(row, 9).Value = part.Item3 ?? m.Description ?? string.Empty;
                sheet.Cell(row, 10).Value = part.Note;
                row++;
            }
        }

        sheet.Columns().AdjustToContents(1, Math.Min(row, 200));
    }

    private static void AddCategories(XLWorkbook book, ImportTexts texts, Account account)
    {
        var categories = book.AddWorksheet("Categorias");
        categories.Cell(1, 1).Value = "Categoria";
        categories.Cell(1, 2).Value = "Subcategoria";
        categories.Cell(1, 3).Value = "Tipo";
        var r = 2;
        foreach (var link in account.SubCategories.Where(s => s.SubCategory is { IsDeleted: false }).OrderBy(s => s.RequiredSubCategory.Category?.Name?.Value))
        {
            categories.Cell(r, 1).Value = link.RequiredSubCategory.Category?.Name?.Value ?? string.Empty;
            categories.Cell(r, 2).Value = link.EffectiveName;
            categories.Cell(r, 3).Value = texts.Types[link.RequiredSubCategory.Category?.Type == MovementType.MoneyDeposit ? "income" : "expense"];
            r++;
        }
    }

    private static void AddBudgets(XLWorkbook book, Account account, List<AnnualBudget> budgets)
    {
        var names = account.SubCategories.Where(s => s.SubCategory is not null).ToDictionary(s => s.SubCategoryId, s => s.EffectiveName);
        var plan = book.AddWorksheet("Orçamentos");
        plan.Cell(1, 1).Value = "Ano";
        plan.Cell(1, 2).Value = "Subcategoria";
        for (var month = 1; month <= 12; month++)
        {
            plan.Cell(1, 2 + month).Value = month;
        }

        plan.Cell(1, 15).Value = "Já guardado";

        var r = 2;
        foreach (var budget in budgets)
        {
            foreach (var line in budget.Lines)
            {
                plan.Cell(r, 1).Value = budget.Year;
                plan.Cell(r, 2).Value = names.GetValueOrDefault(line.SubCategoryId, line.SubCategoryId.ToString());
                var amounts = line.Amounts.ToArray();
                for (var month = 0; month < Math.Min(12, amounts.Length); month++)
                {
                    plan.Cell(r, 3 + month).Value = amounts[month];
                }

                plan.Cell(r, 15).Value = line.OpeningReserve;
                r++;
            }
        }
    }

    private static void AddReadMe(XLWorkbook book, Account account)
    {
        var note = book.AddWorksheet("Leia-me");
        note.Cell(1, 1).Value = $"Conta: {account.Name.Value} · Moeda: {account.Currency?.Iso} · Exportado em {DateTime.UtcNow:dd/MM/yyyy HH:mm} UTC";
        note.Cell(2, 1).Value = "Todos os movimentos da conta, inclusive os fora do histórico do plano.";
        note.Cell(3, 1).Value = "Movimentos divididos saem com uma linha por divisão e pagamentos de fatura saem marcados na coluna Observação: " +
                                "essas linhas não podem ser importadas de volta (a importação não aceita divisão nem pagamento de fatura).";
        note.Cell(4, 1).Value = "Saques no cartão (transferências) ficam na aba Transferências, que a importação ignora.";
    }

    /// <summary>
    /// Sheet "Transferências" (spec transferencias §5): the card cash advances, neither income nor expense, apart from the
    /// movements the import reads.
    /// </summary>
    private static void AddTransfers(XLWorkbook book, IReadOnlyList<FinancialMovement> transfers)
    {
        var sheet = book.AddWorksheet("Transferências");
        string[] headers = ["Data", "Nome", "Valor", "Tipo", "Cartão", "Fatura", "Descrição"];
        for (var c = 0; c < headers.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = headers[c];
            sheet.Cell(1, c + 1).Style.Font.Bold = true;
        }

        var row = 2;
        foreach (var m in transfers)
        {
            sheet.Cell(row, 1).Value = m.Date.Date;
            sheet.Cell(row, 1).Style.DateFormat.Format = "dd/mm/yyyy";
            sheet.Cell(row, 2).Value = m.Name;
            sheet.Cell(row, 3).Value = m.Value;
            sheet.Cell(row, 4).Value = "Saque no cartão";
            sheet.Cell(row, 5).Value = m.PaymentMethod?.Name?.Value ?? string.Empty;
            sheet.Cell(row, 6).Value = m.InvoiceYear is { } y && m.InvoiceMonth is { } mo ? $"{y:0000}-{mo:00}" : string.Empty;
            sheet.Cell(row, 7).Value = m.Description ?? string.Empty;
            row++;
        }

        sheet.Columns().AdjustToContents(1, Math.Min(row, 200));
    }
}
