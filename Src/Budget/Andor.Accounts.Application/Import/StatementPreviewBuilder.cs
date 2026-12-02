using System.Globalization;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.PaymentMethods;
using static Andor.Accounts.Application.Import.ImportColumns;

namespace Andor.Accounts.Application.Import;

/// <summary>
/// The review of a statement read by the AI: the same rows, suggestions (AUTO), errors, card invoices and duplicates
/// as a spreadsheet, so the person reviews and imports it on the same screen. The AI ids are only accepted when they
/// belong to the account (and fit the type); otherwise the history of the name, otherwise an error to fix. Pure.
/// </summary>
public static class StatementPreviewBuilder
{
    public const int MaxNameLength = 120;
    public const int MaxDescriptionLength = 500;

    public static ImportPreviewOutput Build(StatementReading reading, ImportContext context, IReadOnlyList<ExistingMovement> existing,
        DateOnly today)
    {
        var statement = reading.Statement;
        var card = Usable(context, statement.PaymentMethodId);
        var rows = (statement.Rows ?? [])
            .Take(ISpreadsheetReader.MaxRows)
            .Select((row, index) => BuildRow(index + 1, row, card, context, today));
        return ImportPreviewBuilder.Assemble(reading.FileName, "pt-BR", rows, existing) with
        {
            Source = ImportSources.Statement,
            DocumentType = statement.DocumentType,
            Usage = reading.Usage,
        };
    }

    private static ImportPaymentMethod? Usable(ImportContext context, string? id)
        => Guid.TryParse(id, out var guid) ? context.UsableMethods.FirstOrDefault(m => m.Id == guid) : null;

    /// <summary>"2026-10-01", or the day/month formats a model may still return.</summary>
    public static DateOnly? ParseDate(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? null
            : ImportParsing.Date(new SpreadsheetCell(text.Trim()));

    private static ImportPreviewRowOutput BuildRow(int line, ProposedStatementRow proposed, ImportPaymentMethod? card, ImportContext context,
        DateOnly today)
    {
        var errors = new List<ImportRowErrorOutput>();
        void Error(string field, string code, string message) => errors.Add(new ImportRowErrorOutput(field, code, message));

        var date = ParseDate(proposed.Date);
        if (date is null)
        {
            Error(Date, string.IsNullOrWhiteSpace(proposed.Date) ? "date_required" : "invalid_date", "Invalid date.");
        }

        var name = (proposed.Name ?? string.Empty).Trim();
        if (name.Length > MaxNameLength)
        {
            name = name[..MaxNameLength].TrimEnd();
        }

        if (name.Length == 0)
        {
            Error(Name, "name_required", "Name is required.");
        }

        var description = proposed.Description?.Trim();
        if (description is { Length: > MaxDescriptionLength })
        {
            description = description[..MaxDescriptionLength].TrimEnd();
        }

        var value = Math.Round(Math.Abs(proposed.Amount), 2, MidpointRounding.AwayFromZero);
        if (value <= 0)
        {
            Error(Value, "invalid_value", "Use a value greater than zero.");
        }

        var kind = proposed.Type?.ToLowerInvariant() == "income" ? "income" : "expense";
        var history = context.History.GetValueOrDefault(MovementNames.Normalize(name));

        // subcategory: the AI's (of the account and of the type), else the history of the name
        ImportSubCategory? sub = null;
        if (Guid.TryParse(proposed.SubCategoryId, out var subId))
        {
            sub = context.SubCategories.FirstOrDefault(s => s.Id == subId && s.Type == kind);
        }

        if (sub is null && history?.SubCategoryId is { } suggested)
        {
            sub = context.SubCategories.FirstOrDefault(s => s.Id == suggested && s.Type == kind);
        }

        if (sub is null)
        {
            Error(Category, "no_category", "No category.");
        }

        // payment: the card of a card statement, else the AI's per row, else the history of the name
        var method = card ?? Usable(context, proposed.PaymentMethodId);
        if (method is null && history?.PaymentMethodId is { } suggestedMethod)
        {
            method = context.UsableMethods.FirstOrDefault(m => m.Id == suggestedMethod);
        }

        if (method is null)
        {
            Error(Payment, "no_payment", "No payment method.");
        }

        var status = date is { } d ? ImportParsing.StatusByDate(d, today) : "realized";
        MovementInvoiceOutput? invoice = null;
        if (method?.Kind == (int)PaymentMethodKind.Credit && date is { } purchase && method.ClosingDay is { } closingDay)
        {
            var period = InvoicePeriod.ForPurchase(purchase, closingDay);
            invoice = new MovementInvoiceOutput(method.Id.ToString(), period.Year, period.Month);
        }

        return new ImportPreviewRowOutput(
            line,
            date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            date is null ? proposed.Date : null,
            name,
            string.IsNullOrWhiteSpace(description) ? null : description,
            value > 0 ? value : null,
            kind,
            sub is null ? null : new ImportSubCategoryOutput(sub.Id.ToString(), sub.Name, sub.CategoryId.ToString(), sub.CategoryName),
            sub is not null,
            method is null ? null : new ImportPaymentMethodOutput(method.Id.ToString(), method.Name, method.KindCode),
            method is not null,
            status,
            invoice,
            errors,
            null);
    }
}
