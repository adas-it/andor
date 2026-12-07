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

    private static MovementInvoiceOutput? InvoiceOf(ImportPaymentMethod? method, DateOnly? date)
    {
        if (method?.Kind != (int)PaymentMethodKind.Credit || date is not { } purchase || method.ClosingDay is not { } closingDay)
        {
            return null;
        }

        var period = InvoicePeriod.ForPurchase(purchase, closingDay);
        return new MovementInvoiceOutput(method.Id.ToString(), period.Year, period.Month);
    }

    private static string? Clip(string? text, int max)
    {
        var trimmed = text?.Trim();
        return trimmed is not null && trimmed.Length > max ? trimmed[..max].TrimEnd() : trimmed;
    }

    /// <summary>The AI's (of the account and of the type), else the history of the name.</summary>
    private static ImportSubCategory? ChooseSubCategory(ProposedStatementRow proposed, ImportContext context, NameHistory? history, string kind)
    {
        var proposedSub = Guid.TryParse(proposed.SubCategoryId, out var subId)
            ? context.SubCategories.FirstOrDefault(s => s.Id == subId && s.Type == kind)
            : null;
        return proposedSub ?? (history?.SubCategoryId is { } suggested
            ? context.SubCategories.FirstOrDefault(s => s.Id == suggested && s.Type == kind)
            : null);
    }

    /// <summary>The card of a card statement, else the AI's per row, else the history of the name.</summary>
    private static ImportPaymentMethod? ChooseMethod(ProposedStatementRow proposed, ImportPaymentMethod? card, ImportContext context,
        NameHistory? history)
        => card ?? Usable(context, proposed.PaymentMethodId) ?? (history?.PaymentMethodId is { } suggested
            ? context.UsableMethods.FirstOrDefault(m => m.Id == suggested)
            : null);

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

        var name = Clip(proposed.Name, MaxNameLength) ?? string.Empty;
        if (name.Length == 0)
        {
            Error(Name, "name_required", "Name is required.");
        }

        var description = Clip(proposed.Description, MaxDescriptionLength);

        var value = Math.Round(Math.Abs(proposed.Amount), 2, MidpointRounding.AwayFromZero);
        if (value <= 0)
        {
            Error(Value, "invalid_value", "Use a value greater than zero.");
        }

        var kind = proposed.Type?.ToLowerInvariant() == "income" ? "income" : "expense";
        var history = context.History.GetValueOrDefault(MovementNames.Normalize(name));

        var sub = ChooseSubCategory(proposed, context, history, kind);
        if (sub is null)
        {
            Error(Category, "no_category", "No category.");
        }

        var method = ChooseMethod(proposed, card, context, history);
        if (method is null)
        {
            Error(Payment, "no_payment", "No payment method.");
        }

        var status = date is { } d ? ImportParsing.StatusByDate(d, today) : "realized";
        var invoice = InvoiceOf(method, date);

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
