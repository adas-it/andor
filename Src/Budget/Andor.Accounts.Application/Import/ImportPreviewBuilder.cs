using System.Globalization;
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

            // the separator that comes last is the decimal one when both appear; a single one followed by up to 2
            // digits is decimal; otherwise it groups thousands ("1.234" = 1234, "1,234.56" = 1234.56, "1.234,56" = 1234.56)
            var lastComma = text.LastIndexOf(',');
            var lastDot = text.LastIndexOf('.');
            char? decimalSeparator = null;
            if (lastComma >= 0 && lastDot >= 0)
            {
                decimalSeparator = lastComma > lastDot ? ',' : '.';
            }
            else if (lastComma >= 0 || lastDot >= 0)
            {
                var separator = lastComma >= 0 ? ',' : '.';
                var position = Math.Max(lastComma, lastDot);
                if (text.Count(c => c == separator) == 1 && text.Length - position - 1 is > 0 and <= 2)
                {
                    decimalSeparator = separator;
                }
            }

            var digits = new System.Text.StringBuilder();
            foreach (var c in text)
            {
                if (char.IsDigit(c) || c == '-')
                {
                    _ = digits.Append(c);
                }
                else if (c == decimalSeparator)
                {
                    _ = digits.Append('.');
                }
            }

            return decimal.TryParse(digits.ToString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var value)
                ? Math.Round(value, 2, MidpointRounding.AwayFromZero)
                : null;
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

        private static ImportPreviewRowOutput BuildRow(SpreadsheetRow raw, ImportVocabulary vocabulary, ImportContext context, DateOnly today)
        {
            var errors = new List<ImportRowErrorOutput>();

            // date
            var dateCell = raw.Cell(Date);
            var date = ImportParsing.Date(dateCell);
            if (dateCell.IsEmpty)
            {
                errors.Add(Error(Date, "date_required", "Date is required."));
            }
            else if (date is null)
            {
                errors.Add(Error(Date, "invalid_date", "Invalid date."));
            }

            // name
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

            // value + type (negative with an empty type = expense)
            var value = ImportParsing.Value(raw.Cell(Value));
            var typeText = MovementNames.Fold(raw.Cell(ImportColumns.Type).Text);
            string? type = typeText.Length == 0 ? null : vocabulary.Types.GetValueOrDefault(typeText);
            if (value is < 0)
            {
                type ??= typeText.Length == 0 ? "expense" : type;
                value = -value;
            }

            if (value is null || value <= 0)
            {
                errors.Add(Error(Value, "invalid_value", "Use a value greater than zero."));
            }

            if (typeText.Length == 0 && type is null)
            {
                errors.Add(Error(ImportColumns.Type, "type_required", "Type is required."));
            }
            else if (type is null)
            {
                errors.Add(Error(ImportColumns.Type, "invalid_type", "Unknown type: " + raw.Cell(ImportColumns.Type).Text.Trim()));
            }
            else if (type == "transfer")
            {
                errors.Add(Error(ImportColumns.Type, "transfer_not_importable", "A card cash advance is added from the movement dialog."));
                type = null;
            }

            var kind = type ?? "expense";
            var history = context.History.GetValueOrDefault(MovementNames.Normalize(name));

            // category + subcategory
            ImportSubCategory? sub = null;
            var subAuto = false;
            var categoryText = MovementNames.Fold(raw.Cell(Category).Text);
            var subText = MovementNames.Fold(raw.Cell(SubCategory).Text);
            if (categoryText.Length > 0)
            {
                var category = context.Categories.FirstOrDefault(c => vocabulary.Matches(c.Name, categoryText));
                if (category is null)
                {
                    errors.Add(Error(Category, "category_not_found", "Category not found: " + raw.Cell(Category).Text.Trim()));
                }
                else if (subText.Length > 0)
                {
                    var anySub = context.SubCategories.FirstOrDefault(s => vocabulary.Matches(s.Name, subText) && s.CategoryId == category.Id)
                                 ?? context.SubCategories.FirstOrDefault(s => vocabulary.Matches(s.Name, subText));
                    if (anySub is null)
                    {
                        errors.Add(Error(SubCategory, "subcategory_not_found", "Subcategory not found: " + raw.Cell(SubCategory).Text.Trim()));
                    }
                    else if (anySub.CategoryId != category.Id)
                    {
                        errors.Add(Error(SubCategory, "subcategory_wrong_category", $"{anySub.Name} is not in {category.Name}."));
                    }
                    else
                    {
                        sub = anySub;
                    }
                }
                else
                {
                    // the most used of the category in the account, else the first by order
                    sub = context.SubCategories.Where(s => s.CategoryId == category.Id)
                        .OrderByDescending(s => context.SubCategoryUsage.GetValueOrDefault(s.Id))
                        .ThenBy(s => s.Order)
                        .FirstOrDefault();
                    subAuto = sub is not null;
                    if (sub is null)
                    {
                        errors.Add(Error(SubCategory, "subcategory_not_found", "The category has no subcategory."));
                    }
                }
            }
            else if (history?.SubCategoryId is { } suggested && context.SubCategories.FirstOrDefault(s => s.Id == suggested) is { } fromHistory &&
                     fromHistory.Type == kind)
            {
                sub = fromHistory;
                subAuto = true;
            }
            else
            {
                errors.Add(Error(Category, "no_category", "No category."));
            }

            if (sub is not null && type is not null && sub.Type != type)
            {
                errors.Add(Error(SubCategory, "subcategory_wrong_type", $"{sub.Name} is not of this type."));
            }

            // payment method (active only; "Pagamento de fatura" refused; cards as "Crédito {nome}" or by name)
            ImportPaymentMethod? method = null;
            var methodAuto = false;
            var paymentText = MovementNames.Fold(raw.Cell(Payment).Text);
            if (paymentText.Length > 0)
            {
                var candidate = FindMethod(context.PaymentMethods, paymentText, vocabulary);
                if (candidate is null)
                {
                    errors.Add(Error(Payment, "payment_not_found", "Payment method not found: " + raw.Cell(Payment).Text.Trim()));
                }
                else if (candidate.Kind == (int)PaymentMethodKind.InvoicePayment)
                {
                    errors.Add(Error(Payment, "invoice_payment_not_allowed", "Use the movement screen for invoice payments."));
                }
                else if (!candidate.IsActive)
                {
                    errors.Add(Error(Payment, "payment_inactive", "This payment method is deactivated: " + candidate.Name));
                }
                else
                {
                    method = candidate;
                }
            }
            else if (history?.PaymentMethodId is { } suggestedMethod && context.UsableMethods.FirstOrDefault(m => m.Id == suggestedMethod) is { } fromHistory)
            {
                method = fromHistory;
                methodAuto = true;
            }
            else
            {
                errors.Add(Error(Payment, "no_payment", "No payment method."));
            }

            // status: credit always from the date; otherwise the column, or the date
            var isCredit = method?.Kind == (int)PaymentMethodKind.Credit;
            var statusText = MovementNames.Fold(raw.Cell(Status).Text);
            string status;
            if (isCredit || statusText.Length == 0)
            {
                status = date is { } d ? ImportParsing.StatusByDate(d, today) : "realized";
            }
            else if (vocabulary.Statuses.TryGetValue(statusText, out var parsedStatus))
            {
                status = parsedStatus;
            }
            else
            {
                status = date is { } d ? ImportParsing.StatusByDate(d, today) : "realized";
                errors.Add(Error(Status, "invalid_status", "Unknown status: " + raw.Cell(Status).Text.Trim()));
            }

            MovementInvoiceOutput? invoice = null;
            if (isCredit && date is { } purchase && method!.ClosingDay is { } closingDay)
            {
                var period = InvoicePeriod.ForPurchase(purchase, closingDay);
                invoice = new MovementInvoiceOutput(method.Id.ToString(), period.Year, period.Month);
            }

            return new ImportPreviewRowOutput(
                raw.Line,
                date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                dateCell.Date is null ? dateCell.Text.Trim() : null,
                name,
                description.Length == 0 ? null : description,
                value,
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
