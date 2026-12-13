using System.Globalization;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Contracts.FinancialMovements.Import;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.PaymentMethods;
using static Andor.Accounts.Application.Import.ImportColumns;

namespace Andor.Accounts.Application.Import
{
    /// <summary>Column keys of the data sheet (the same keys as the texts of the templates).</summary>
    public static class ImportColumns
    {
        public const string Date = "date";
        public const string Name = "name";
        public const string Value = "value";
        public const string Type = "type";
        public const string Category = "category";
        public const string SubCategory = "subCategory";
        public const string Payment = "payment";
        public const string Status = "status";
        public const string Description = "description";
    }

    /// <summary>Parsing of the cells that do not depend on the account.</summary>
    public static class ImportParsing
    {
        private static readonly string[] DateFormats = ["dd/MM/yyyy", "d/M/yyyy", "dd/MM/yy", "yyyy-MM-dd", "dd-MM-yyyy", "dd.MM.yyyy"];

        /// <summary>Excel date cell, an OLE number, <c>dd/mm/aaaa</c> or ISO. A day that does not exist (31/09) is invalid.</summary>
        public static DateOnly? Date(SpreadsheetCell cell)
        {
            if (cell.Date is { } date)
            {
                return DateOnly.FromDateTime(date);
            }

            if (cell.Number is { } number and > 20000 and < 80000)
            {
                return DateOnly.FromDateTime(DateTime.FromOADate(number));
            }

            var text = cell.Text.Trim();
            if (text.IndexOf(' ', StringComparison.Ordinal) is > 0 and var space)
            {
                text = text[..space]; // "31/08/2026 00:00:00" from a CSV export
            }

            return DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                ? DateOnly.FromDateTime(parsed)
                : null;
        }

        /// <summary>A number cell, or text with <c>,</c> or <c>.</c> as decimal separator (<c>1.234,56</c>, <c>1,234.56</c>, <c>1234.56</c>).</summary>
        public static decimal? Value(SpreadsheetCell cell)
        {
            if (cell.Number is { } number)
            {
                return Math.Round((decimal)number, 2, MidpointRounding.AwayFromZero);
            }

            var text = new string(cell.Text.Where(c => char.IsDigit(c) || c is ',' or '.' or '-').ToArray());
            if (!text.Any(char.IsDigit))
            {
                return null;
            }

            var decimalSeparator = DecimalSeparator(text);
            var digits = new string(text
                .Where(c => char.IsDigit(c) || c == '-' || c == decimalSeparator)
                .Select(c => c == decimalSeparator ? '.' : c)
                .ToArray());

            return decimal.TryParse(digits, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var value)
                ? Math.Round(value, 2, MidpointRounding.AwayFromZero)
                : null;
        }

        /// <summary>
        /// The separator that comes last is the decimal one when both appear; a single one followed by up to 2 digits is
        /// decimal; otherwise it groups thousands ("1.234" = 1234, "1,234.56" = 1234.56, "1.234,56" = 1234.56).
        /// </summary>
        private static char? DecimalSeparator(string text)
        {
            var lastComma = text.LastIndexOf(',');
            var lastDot = text.LastIndexOf('.');
            if (lastComma < 0 && lastDot < 0)
            {
                return null;
            }

            var separator = lastComma > lastDot ? ',' : '.';
            if (lastComma >= 0 && lastDot >= 0)
            {
                return separator;
            }

            var after = text.Length - Math.Max(lastComma, lastDot) - 1;
            return text.Count(c => c == separator) == 1 && after is > 0 and <= 2 ? separator : null;
        }

        public static string StatusByDate(DateOnly date, DateOnly today) => date > today ? "planned" : "realized";
    }

    /// <summary>
    /// The review of a spreadsheet: every row resolved against the account, with the suggestions (AUTO), the errors,
    /// the invoice of the card purchases and the possible duplicates. Pure: nothing is read or saved here.
    /// </summary>
    public static class ImportPreviewBuilder
    {
        private static ImportRowErrorOutput Error(string field, string code, string message) => new(field, code, message);

        public static ImportPreviewOutput Build(string fileName, SpreadsheetContent content, ImportContext context,
            IReadOnlyList<ExistingMovement> existing, DateOnly today)
        {
            var rows = new List<ImportPreviewRowOutput>();
            foreach (var raw in content.Rows)
            {
                var cells = ColumnsInOrder.Select(k => raw.Cell(k).Text);
                if (content.Vocabulary.ExampleRows.Contains(ImportVocabulary.RowKey(cells)))
                {
                    continue; // a template example pasted by mistake
                }

                rows.Add(BuildRow(raw, content.Vocabulary, context, today));
            }

            return Assemble(fileName, content.DetectedLanguage, rows, existing);
        }

        /// <summary>
        /// Marks the possible duplicates (an existing movement with the same date, normalized name and value, or an
        /// earlier row of the file) and adds the summary. Shared by the spreadsheet and the statement read by the AI.
        /// </summary>
        public static ImportPreviewOutput Assemble(string fileName, string language, IEnumerable<ImportPreviewRowOutput> built,
            IReadOnlyList<ExistingMovement> existing)
        {
            var rows = new List<ImportPreviewRowOutput>();
            var seen = new Dictionary<(DateOnly, string, decimal), int>();
            var existingByKey = existing
                .GroupBy(x => (x.Date, x.NormalizedName, x.Value))
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var current in built)
            {
                var row = current;
                if (row.Date is { } d && row.Value is { } v && !string.IsNullOrWhiteSpace(row.Name))
                {
                    var key = (DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture), MovementNames.Normalize(row.Name), v);
                    if (existingByKey.TryGetValue(key, out var match))
                    {
                        row = row with
                        {
                            DuplicateOf = new ImportDuplicateOutput(match.Id.ToString(), match.Date.ToString("yyyy-MM-dd"), match.Name, match.Value, null),
                        };
                    }
                    else if (seen.TryGetValue(key, out var line))
                    {
                        row = row with { DuplicateOf = new ImportDuplicateOutput(null, null, null, null, line) };
                    }
                    else
                    {
                        seen[key] = row.Line;
                    }
                }

                rows.Add(row);
            }

            var ready = rows.Where(r => r.Errors.Count == 0 && r.DuplicateOf is null).ToList();
            var summary = new ImportPreviewSummaryOutput(
                rows.Count,
                rows.Count(r => r.SubCategoryAuto || r.PaymentMethodAuto),
                rows.Count(r => r.Errors.Count > 0),
                rows.Count(r => r.DuplicateOf is not null),
                ready.Count,
                ready.Sum(r => r.Type == "income" ? r.Value ?? 0 : -(r.Value ?? 0)));
            return new ImportPreviewOutput(Path.GetFileName(fileName), language, rows, summary);
        }

        public static readonly string[] ColumnsInOrder = [Date, Name, Value, ImportColumns.Type, Category, SubCategory, Payment, Status, Description];

        private sealed record RowValues(DateOnly? Date, string Name, string Description, decimal? Value, string? Type);

        private sealed record SubCategoryChoice(ImportSubCategory? SubCategory, bool Auto);

        private sealed record MethodChoice(ImportPaymentMethod? Method, bool Auto);

        private static ImportPreviewRowOutput BuildRow(SpreadsheetRow raw, ImportVocabulary vocabulary, ImportContext context, DateOnly today)
        {
            var errors = new List<ImportRowErrorOutput>();
            var values = ReadValues(raw, vocabulary, errors);
            var kind = values.Type ?? "expense";
            var history = context.History.GetValueOrDefault(MovementNames.Normalize(values.Name));

            var (sub, subAuto) = ChooseSubCategory(raw, vocabulary, context, history?.SubCategoryId, kind, errors);
            if (sub is not null && values.Type is not null && sub.Type != values.Type)
            {
                errors.Add(Error(SubCategory, "subcategory_wrong_type", $"{sub.Name} is not of this type."));
            }

            var (method, methodAuto) = ChooseMethod(raw, vocabulary, context, history?.PaymentMethodId, errors);
            CheckPeriods(values.Date, sub, method, errors);
            var isCredit = method?.Kind == (int)PaymentMethodKind.Credit;
            var status = ReadStatus(raw, vocabulary, isCredit, values.Date, today, errors);

            MovementInvoiceOutput? invoice = null;
            if (isCredit && values.Date is { } purchase && method!.ClosingDay is { } closingDay)
            {
                var period = InvoicePeriod.ForPurchase(purchase, closingDay);
                invoice = new MovementInvoiceOutput(method.Id.ToString(), period.Year, period.Month);
            }

            var dateCell = raw.Cell(Date);
            return new ImportPreviewRowOutput(
                raw.Line,
                values.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                dateCell.Date is null ? dateCell.Text.Trim() : null,
                values.Name,
                values.Description.Length == 0 ? null : values.Description,
                values.Value,
                kind,
                sub is null ? null : new ImportSubCategoryOutput(sub.Id.ToString(), sub.Name, sub.CategoryId.ToString(), sub.CategoryName),
                subAuto,
                method is null ? null : new ImportPaymentMethodOutput(method.Id.ToString(), method.Name, method.KindCode),
                methodAuto,
                status,
                invoice,
                errors,
                null);
        }

        /// <summary>The subcategory and the method must be in use in the month of the row.</summary>
        private static void CheckPeriods(DateOnly? date, ImportSubCategory? sub, ImportPaymentMethod? method, List<ImportRowErrorOutput> errors)
        {
            if (date is not { } day)
            {
                return;
            }

            var at = day.ToDateTime(TimeOnly.MinValue);
            if (sub is not null && !ValidityPeriod.Covers(sub.ValidFrom, sub.ValidTo, at))
            {
                errors.Add(Error(SubCategory, "subcategory_outside_period", $"{sub.Name} is not used in the month of this row."));
            }

            if (method is not null && !ValidityPeriod.Covers(method.ValidFrom, method.ValidTo, at))
            {
                errors.Add(Error(Payment, "payment_outside_period", $"{method.Name} is not used in the month of this row."));
            }
        }

        /// <summary>The typed columns: date, name, description, value and type.</summary>
        private static RowValues ReadValues(SpreadsheetRow raw, ImportVocabulary vocabulary, List<ImportRowErrorOutput> errors)
        {
            var date = ReadDate(raw.Cell(Date), errors);

            var name = raw.Cell(Name).Text.Trim();
            if (name.Length == 0)
            {
                errors.Add(Error(Name, "name_required", "Name is required."));
            }
            else if (name.Length > 120)
            {
                errors.Add(Error(Name, "name_too_long", "Up to 120 characters."));
            }

            var description = raw.Cell(Description).Text.Trim();
            if (description.Length > 500)
            {
                errors.Add(Error(Description, "description_too_long", "Up to 500 characters."));
            }

            var (value, type) = ReadValueAndType(raw, vocabulary, errors);
            return new RowValues(date, name, description, value, type);
        }

        private static DateOnly? ReadDate(SpreadsheetCell cell, List<ImportRowErrorOutput> errors)
        {
            var date = ImportParsing.Date(cell);
            if (cell.IsEmpty)
            {
                errors.Add(Error(Date, "date_required", "Date is required."));
            }
            else if (date is null)
            {
                errors.Add(Error(Date, "invalid_date", "Invalid date."));
            }

            return date;
        }

        /// <summary>A negative value with an empty type is an expense.</summary>
        private static (decimal? Value, string? Type) ReadValueAndType(SpreadsheetRow raw, ImportVocabulary vocabulary,
            List<ImportRowErrorOutput> errors)
        {
            var value = ImportParsing.Value(raw.Cell(Value));
            var typeText = MovementNames.Fold(raw.Cell(ImportColumns.Type).Text);
            string? type = typeText.Length == 0 ? null : vocabulary.Types.GetValueOrDefault(typeText);
            if (value is < 0)
            {
                type ??= typeText.Length == 0 ? "expense" : null;
                value = -value;
            }

            if (value is null || value <= 0)
            {
                errors.Add(Error(Value, "invalid_value", "Use a value greater than zero."));
            }

            if (type is null)
            {
                errors.Add(typeText.Length == 0
                    ? Error(ImportColumns.Type, "type_required", "Type is required.")
                    : Error(ImportColumns.Type, "invalid_type", "Unknown type: " + raw.Cell(ImportColumns.Type).Text.Trim()));
            }
            else if (type == "transfer")
            {
                errors.Add(Error(ImportColumns.Type, "transfer_not_importable", "A card cash advance is added from the movement dialog."));
                type = null;
            }

            return (value, type);
        }

        /// <summary>By the category and subcategory columns, or by what the account did with this name before.</summary>
        private static SubCategoryChoice ChooseSubCategory(SpreadsheetRow raw, ImportVocabulary vocabulary, ImportContext context,
            Guid? suggested, string kind, List<ImportRowErrorOutput> errors)
        {
            var categoryText = MovementNames.Fold(raw.Cell(Category).Text);
            if (categoryText.Length == 0)
            {
                if (suggested is { } id && context.SubCategories.FirstOrDefault(s => s.Id == id) is { } fromHistory && fromHistory.Type == kind)
                {
                    return new SubCategoryChoice(fromHistory, true);
                }

                errors.Add(Error(Category, "no_category", "No category."));
                return new SubCategoryChoice(null, false);
            }

            var category = context.Categories.FirstOrDefault(c => vocabulary.Matches(c.Name, categoryText));
            if (category is null)
            {
                errors.Add(Error(Category, "category_not_found", "Category not found: " + raw.Cell(Category).Text.Trim()));
                return new SubCategoryChoice(null, false);
            }

            var subText = MovementNames.Fold(raw.Cell(SubCategory).Text);
            return subText.Length > 0
                ? new SubCategoryChoice(NamedSubCategory(raw, vocabulary, context, category, subText, errors), false)
                : MostUsedSubCategory(context, category.Id, errors);
        }

        private static ImportSubCategory? NamedSubCategory(SpreadsheetRow raw, ImportVocabulary vocabulary, ImportContext context,
            ImportCategory category, string subText, List<ImportRowErrorOutput> errors)
        {
            var found = context.SubCategories.FirstOrDefault(s => vocabulary.Matches(s.Name, subText) && s.CategoryId == category.Id)
                        ?? context.SubCategories.FirstOrDefault(s => vocabulary.Matches(s.Name, subText));
            if (found is null)
            {
                errors.Add(Error(SubCategory, "subcategory_not_found", "Subcategory not found: " + raw.Cell(SubCategory).Text.Trim()));
                return null;
            }

            if (found.CategoryId != category.Id)
            {
                errors.Add(Error(SubCategory, "subcategory_wrong_category", $"{found.Name} is not in {category.Name}."));
                return null;
            }

            return found;
        }

        /// <summary>The most used of the category in the account, else the first by order.</summary>
        private static SubCategoryChoice MostUsedSubCategory(ImportContext context, Guid categoryId, List<ImportRowErrorOutput> errors)
        {
            var sub = context.SubCategories.Where(s => s.CategoryId == categoryId)
                .OrderByDescending(s => context.SubCategoryUsage.GetValueOrDefault(s.Id))
                .ThenBy(s => s.Order)
                .FirstOrDefault();
            if (sub is null)
            {
                errors.Add(Error(SubCategory, "subcategory_not_found", "The category has no subcategory."));
            }

            return new SubCategoryChoice(sub, sub is not null);
        }

        /// <summary>Active methods only; "Pagamento de fatura" refused; cards as "Crédito {nome}" or by name.</summary>
        private static MethodChoice ChooseMethod(SpreadsheetRow raw, ImportVocabulary vocabulary, ImportContext context, Guid? suggested,
            List<ImportRowErrorOutput> errors)
        {
            var paymentText = MovementNames.Fold(raw.Cell(Payment).Text);
            if (paymentText.Length == 0)
            {
                if (suggested is { } id && context.UsableMethods.FirstOrDefault(m => m.Id == id) is { } fromHistory)
                {
                    return new MethodChoice(fromHistory, true);
                }

                errors.Add(Error(Payment, "no_payment", "No payment method."));
                return new MethodChoice(null, false);
            }

            var candidate = FindMethod(context.PaymentMethods, paymentText, vocabulary);
            var refusal = candidate switch
            {
                null => Error(Payment, "payment_not_found", "Payment method not found: " + raw.Cell(Payment).Text.Trim()),
                { Kind: (int)PaymentMethodKind.InvoicePayment } =>
                    Error(Payment, "invoice_payment_not_allowed", "Use the movement screen for invoice payments."),
                { IsActive: false } => Error(Payment, "payment_inactive", "This payment method is deactivated: " + candidate.Name),
                _ => null,
            };
            if (refusal is not null)
            {
                errors.Add(refusal);
                return new MethodChoice(null, false);
            }

            return new MethodChoice(candidate, false);
        }

        /// <summary>A credit purchase is always by the date; otherwise the column, or the date.</summary>
        private static string ReadStatus(SpreadsheetRow raw, ImportVocabulary vocabulary, bool isCredit, DateOnly? date, DateOnly today,
            List<ImportRowErrorOutput> errors)
        {
            var byDate = date is { } d ? ImportParsing.StatusByDate(d, today) : "realized";
            var statusText = MovementNames.Fold(raw.Cell(Status).Text);
            if (isCredit || statusText.Length == 0)
            {
                return byDate;
            }

            if (vocabulary.Statuses.TryGetValue(statusText, out var parsed))
            {
                return parsed;
            }

            errors.Add(Error(Status, "invalid_status", "Unknown status: " + raw.Cell(Status).Text.Trim()));
            return byDate;
        }

        /// <summary>By the stored name, or the "Crédito {nome}" label of a card (any language).</summary>
        public static ImportPaymentMethod? FindMethod(IEnumerable<ImportPaymentMethod> methods, string folded, ImportVocabulary vocabulary)
        {
            var list = methods.ToList();
            var byName = list.FirstOrDefault(m => vocabulary.Matches(m.Name, folded));
            if (byName is not null)
            {
                return byName;
            }

            foreach (var prefix in vocabulary.CreditLabelPrefixes.Where(p => folded.StartsWith(p, StringComparison.Ordinal)))
            {
                var cardName = folded[prefix.Length..].Trim();
                var card = list.FirstOrDefault(m => m.Kind == (int)PaymentMethodKind.Credit && vocabulary.Matches(m.Name, cardName));
                if (card is not null)
                {
                    return card;
                }
            }

            return null;
        }
    }
}
