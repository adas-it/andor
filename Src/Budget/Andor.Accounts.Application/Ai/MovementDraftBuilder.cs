using System.Globalization;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Application.Ai;

/// <summary>
/// Turns what the model proposed into a draft the account accepts. Every id must be in the context (so in this account
/// and active), otherwise it becomes null; values &gt; 0 with 2 decimals; lines that don't add up fall back to one
/// category; dates outside ±2 years are dropped; a field under 0.6 confidence is left empty with a warning.
/// </summary>
public static class MovementDraftBuilder
{
    public const double MinConfidence = 0.6;

    public static class Warnings
    {
        public const string LowConfidenceAmount = "low_confidence_amount";
        public const string LowConfidenceName = "low_confidence_name";
        public const string LowConfidenceDate = "low_confidence_date";
        public const string LowConfidenceCategory = "low_confidence_category";
        public const string LowConfidencePaymentMethod = "low_confidence_payment_method";
        public const string CurrencyMismatch = "currency_mismatch";
        public const string LinesDiscarded = "lines_discarded";
        public const string DateDiscarded = "date_discarded";
        public const string PayslipTotalsMismatch = "payslip_totals_mismatch";
        public const string NoWithheldMethod = "no_withheld_method";
    }

    public sealed record Result(MovementDraftOutput Draft, IReadOnlyList<string> WarningCodes)
    {
        /// <summary>Neither value nor date: "Não encontrei valor nem data neste arquivo".</summary>
        public bool IsUnreadable => Draft.Value is null && Draft.Date is null;
    }

    private static bool Sure(double? confidence) => confidence is null || confidence >= MinConfidence;

    public static Result Build(ProposedMovement proposal, ExtractionContext context)
    {
        var warnings = new List<string>();
        var aiFields = new List<string>();
        var confidence = proposal.Confidence ?? new ProposedConfidence();
        var kind = string.Equals(proposal.Type, "income", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(proposal.DocumentType, "payslip", StringComparison.OrdinalIgnoreCase)
            ? "income"
            : "expense";
        var documentType = proposal.DocumentType?.ToLowerInvariant() switch
        {
            "invoice" => "invoice",
            "receipt" => "receipt",
            "payment_proof" => "payment_proof",
            "payslip" => "payslip",
            _ => "other",
        };

        // value
        decimal? value = proposal.Amount is > 0 ? Math.Round(proposal.Amount.Value, 2, MidpointRounding.AwayFromZero) : null;
        if (value is not null && !Sure(confidence.Amount))
        {
            value = null;
            warnings.Add(Warnings.LowConfidenceAmount);
        }

        if (value is not null)
        {
            aiFields.Add("value");
        }

        // name (kept as written; upper case is only for display)
        var name = proposal.Name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            name = null;
        }
        else if (!Sure(confidence.Name))
        {
            name = null;
            warnings.Add(Warnings.LowConfidenceName);
        }
        else
        {
            name = name.Length > 120 ? name[..120] : name;
            aiFields.Add("name");
        }

        var description = string.IsNullOrWhiteSpace(proposal.Description) ? null : proposal.Description.Trim();
        if (description is { Length: > 500 })
        {
            description = description[..500];
        }

        if (description is not null)
        {
            aiFields.Add("description");
        }

        if (!string.IsNullOrWhiteSpace(proposal.Currency) &&
            !string.Equals(proposal.Currency.Trim(), context.Currency, StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add(Warnings.CurrencyMismatch);
        }

        // payment method (only active ones of this account are in the context)
        var paymentMethod = Find(context.PaymentMethods, proposal.PaymentMethodId, x => x.Id);
        if (paymentMethod is { Kind: (int)PaymentMethodKind.InvoicePayment })
        {
            paymentMethod = null; // an invoice payment needs card + month: the person picks it
        }

        if (paymentMethod is not null && !Sure(confidence.PaymentMethod))
        {
            paymentMethod = null;
            warnings.Add(Warnings.LowConfidencePaymentMethod);
        }

        if (paymentMethod is not null)
        {
            aiFields.Add("paymentMethod");
        }

        // date + status: invoice due in the future → planned on the due date; otherwise realized on the payment/issue date
        var issue = ParseDate(proposal.IssueDate, context.Today, warnings);
        var due = ParseDate(proposal.DueDate, context.Today, warnings);
        var paid = ParseDate(proposal.PaidDate, context.Today, warnings);
        DateOnly? date;
        string status;
        if (documentType == "invoice" && paid is null && due is { } dueDate && dueDate > context.Today)
        {
            date = dueDate;
            status = "planned";
        }
        else
        {
            date = paid ?? issue ?? due;
            status = "realized";
        }

        if (date is not null && !Sure(confidence.Date))
        {
            date = null;
            warnings.Add(Warnings.LowConfidenceDate);
        }

        DraftInvoiceOutput? invoice = null;
        var isCredit = paymentMethod is { Kind: (int)PaymentMethodKind.Credit };
        if (isCredit)
        {
            // status comes from the date (rule of the list), not from the AI
            status = date is { } d && d > context.Today ? "planned" : "realized";
            if (date is { } purchase && paymentMethod!.ClosingDay is { } closingDay)
            {
                var period = InvoicePeriod.ForPurchase(purchase, closingDay);
                invoice = new DraftInvoiceOutput(period.Year, period.Month);
                aiFields.Add("invoice");
            }
        }

        if (date is not null)
        {
            aiFields.Add("date");
            if (!isCredit)
            {
                aiFields.Add("status");
            }
        }

        // category: one subcategory of the right type, or lines that add up
        var subCategory = Find(context.SubCategories, proposal.SubCategoryId, x => x.Id);
        if (subCategory is not null && subCategory.Type != kind)
        {
            subCategory = null;
        }

        List<DraftLineOutput>? lines = null;
        if (proposal.Lines is { Count: > 0 } proposedLines)
        {
            var resolved = proposedLines
                .Select(l => (Line: l, Sub: Find(context.SubCategories, l.SubCategoryId, x => x.Id)))
                .ToList();
            // a payslip keeps its income items even without a subcategory (the person picks it in the review)
            var payslip = documentType == "payslip";
            var valid = resolved.Count is >= 2 and <= 20
                        && value is not null
                        && resolved.All(r => r.Line.Amount > 0 && (payslip ? r.Sub is null || r.Sub.Type == kind : r.Sub is not null && r.Sub.Type == kind))
                        && resolved.Sum(r => Math.Round(r.Line.Amount, 2, MidpointRounding.AwayFromZero)) == value;
            if (valid)
            {
                lines = resolved.Select(r => new DraftLineOutput(r.Line.Label?.Trim(), r.Sub is null ? null : Output(r.Sub),
                    Math.Round(r.Line.Amount, 2, MidpointRounding.AwayFromZero))).ToList();
            }
            else
            {
                warnings.Add(Warnings.LinesDiscarded);
                subCategory ??= resolved.Select(r => r.Sub).FirstOrDefault(s => s is not null && s.Type == kind);
            }
        }

        if (!Sure(confidence.Category) && (subCategory is not null || lines is not null))
        {
            subCategory = null;
            lines = null;
            warnings.Add(Warnings.LowConfidenceCategory);
        }

        if (lines is not null)
        {
            subCategory = null;
            aiFields.Add("lines");
        }
        else if (subCategory is not null)
        {
            aiFields.Add("subCategory");
        }

        var repeat = proposal.RepeatMonthly == true;
        if (repeat)
        {
            aiFields.Add("repeatMonthly");
        }

        // payslip: gross (value + income lines) and the deductions, each one an expense "withheld at source"
        List<DraftWithholdingOutput>? withholdings = null;
        decimal? netValue = null;
        DraftPaymentMethodOutput? withheldMethod = null;
        if (documentType == "payslip" && proposal.Withholdings is { Count: > 0 } proposedWithholdings)
        {
            withholdings = proposedWithholdings
                .Where(w => w.Amount > 0)
                .Select(w =>
                {
                    var sub = Find(context.SubCategories, w.SubCategoryId, x => x.Id);
                    return new DraftWithholdingOutput(
                        string.IsNullOrWhiteSpace(w.Label) ? "—" : w.Label.Trim(),
                        sub is { Type: "expense" } ? Output(sub) : null,
                        Math.Round(w.Amount, 2, MidpointRounding.AwayFromZero));
                })
                .ToList();
            netValue = proposal.NetAmount is > 0 ? Math.Round(proposal.NetAmount.Value, 2, MidpointRounding.AwayFromZero) : null;
            if (value is null || netValue is null || value - withholdings.Sum(w => w.Value) != netValue)
            {
                warnings.Add(Warnings.PayslipTotalsMismatch);
            }

            var withheld = context.PaymentMethods.FirstOrDefault(m => m.Kind == (int)PaymentMethodKind.WithheldAtSource);
            if (withheld is null)
            {
                warnings.Add(Warnings.NoWithheldMethod);
            }
            else
            {
                withheldMethod = new DraftPaymentMethodOutput(withheld.Id.ToString(), withheld.Name, withheld.Kind);
            }

            aiFields.Add("withholdings");
        }

        var draft = new MovementDraftOutput(
            documentType,
            kind,
            name,
            value,
            context.Currency,
            date?.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc),
            status,
            description,
            subCategory is null ? null : Output(subCategory),
            paymentMethod is null ? null : new DraftPaymentMethodOutput(paymentMethod.Id.ToString(), paymentMethod.Name, paymentMethod.Kind),
            invoice,
            lines,
            repeat,
            aiFields)
        {
            Withholdings = withholdings,
            NetValue = netValue,
            WithholdingPaymentMethod = withheldMethod,
        };
        return new Result(draft, warnings.Distinct().ToList());
    }

    private static DraftSubCategoryOutput Output(ContextSubCategory s)
        => new(s.Id.ToString(), s.Name, s.CategoryId.ToString(), s.CategoryName, s.Icon, s.Color);

    private static T? Find<T>(IEnumerable<T> items, string? id, Func<T, Guid> key) where T : class
        => Guid.TryParse(id, out var guid) ? items.FirstOrDefault(x => key(x) == guid) : null;

    private static DateOnly? ParseDate(string? value, DateOnly today, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            !DateOnly.TryParseExact(value.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return null;
        }

        if (date < today.AddYears(-2) || date > today.AddYears(2))
        {
            warnings.Add(Warnings.DateDiscarded);
            return null;
        }

        return date;
    }
}
