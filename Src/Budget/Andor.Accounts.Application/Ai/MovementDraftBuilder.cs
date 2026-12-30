using System.Globalization;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Domain.FinancialMovements;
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
        public const string RuleSplitMissing = "rule_split_missing";
    }

    public sealed record Result(MovementDraftOutput Draft, IReadOnlyList<string> WarningCodes)
    {
        /// <summary>Neither value nor date: "Não encontrei valor nem data neste arquivo".</summary>
        public bool IsUnreadable => Draft.Value is null && Draft.Date is null;
    }

    private const string Income = "income";
    private const string Expense = "expense";
    private const string Invoice = "invoice";
    private const string Payslip = "payslip";
    private const string Planned = "planned";
    private const string Realized = "realized";

    private static bool Sure(double? confidence) => confidence is null || confidence >= MinConfidence;

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>What is being read: the proposal, the account and what was said about the fields so far.</summary>
    private sealed record Reading(ProposedMovement Proposal, ExtractionContext Context, ProposedConfidence Confidence,
        decimal IgnoredDeductions)
    {
        public List<string> Raised { get; } = [];
        public List<string> AiFields { get; } = [];
    }

    private sealed record When(DateOnly? Date, string Status, DraftInvoiceOutput? Bill);

    private sealed record Classification(ContextSubCategory? SubCategory, List<DraftLineOutput>? Lines);

    private sealed record PayslipTotals(List<DraftWithholdingOutput>? Withholdings, decimal? NetValue, DraftPaymentMethodOutput? Method);

    /// <summary>The draft of a proposal after the rules of the account.</summary>
    public static Result Build(Documents.DocumentRules.Result ruled, ExtractionContext context)
    {
        var built = Build(ruled.Proposal, context, ruled.IgnoredDeductions);
        return ruled.SplitMissing ? built with { WarningCodes = [.. built.WarningCodes, Warnings.RuleSplitMissing] } : built;
    }

    /// <param name="ignoredDeductions">Deductions of the payslip a rule left out: the printed net already misses them.</param>
    public static Result Build(ProposedMovement proposal, ExtractionContext context, decimal ignoredDeductions = 0)
    {
        var reading = new Reading(proposal, context, proposal.Confidence ?? new ProposedConfidence(), ignoredDeductions);
        var kind = string.Equals(proposal.Type, Income, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(proposal.DocumentType, Payslip, StringComparison.OrdinalIgnoreCase)
            ? Income
            : Expense;
        var documentType = DocumentTypeOf(proposal.DocumentType);

        var value = ReadValue(reading);
        var name = ReadName(reading);
        var description = ReadDescription(reading);
        CheckCurrency(reading);
        var paymentMethod = ReadPaymentMethod(reading);
        var when = ReadWhen(reading, documentType, paymentMethod);
        var classification = ReadClassification(reading, kind, documentType, value);
        // what is not in use in the month of the document is left for the person to choose
        if (when.Date is { } day)
        {
            var at = day.ToDateTime(TimeOnly.MinValue);
            if (paymentMethod is not null && !ValidityPeriod.Covers(paymentMethod.ValidFrom, paymentMethod.ValidTo, at))
            {
                paymentMethod = null;
                reading.AiFields.Remove("paymentMethod");
            }

            if (classification.SubCategory is { } found && !ValidityPeriod.Covers(found.ValidFrom, found.ValidTo, at))
            {
                classification = classification with { SubCategory = null };
                reading.AiFields.Remove("subCategory");
            }
        }

        var repeat = proposal.RepeatMonthly == true;
        if (repeat)
        {
            reading.AiFields.Add("repeatMonthly");
        }

        var payslip = ReadPayslip(reading, documentType, value);
        var discount = ReadDiscount(reading, kind, value);
        var plan = ReadInstallmentPlan(reading, kind);
        var payments = plan is null && !repeat && classification.Lines is null && documentType != Payslip && when.Status == Realized
            ? ReadPayments(reading, kind, value, paymentMethod)
            : null;

        var draft = new MovementDraftOutput(
            documentType,
            kind,
            name,
            value,
            context.Currency,
            when.Date?.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc),
            when.Status,
            description,
            classification.SubCategory is null ? null : Output(classification.SubCategory),
            payments is not null ? payments[0].PaymentMethod : paymentMethod is null ? null : new DraftPaymentMethodOutput(paymentMethod.Id.ToString(), paymentMethod.Name, paymentMethod.Kind),
            when.Bill,
            classification.Lines,
            repeat,
            reading.AiFields)
        {
            Withholdings = payslip.Withholdings,
            NetValue = payslip.NetValue,
            IgnoredDeductions = ignoredDeductions,
            WithholdingPaymentMethod = payslip.Method,
            Discount = discount,
            GrossValue = discount is null ? null : value + discount.Value,
            InstallmentPlan = plan,
            Payments = payments,
        };
        return new Result(draft, reading.Raised.Distinct().ToList());
    }

    private static string DocumentTypeOf(string? proposed) => proposed?.ToLowerInvariant() switch
    {
        Invoice => Invoice,
        "receipt" => "receipt",
        "payment_proof" => "payment_proof",
        Payslip => Payslip,
        _ => "other",
    };

    private static decimal? ReadValue(Reading reading)
    {
        decimal? value = reading.Proposal.Amount is > 0 ? Cents(reading.Proposal.Amount.Value) : null;
        if (value is null)
        {
            return null;
        }

        if (!Sure(reading.Confidence.Amount))
        {
            reading.Raised.Add(Warnings.LowConfidenceAmount);
            return null;
        }

        reading.AiFields.Add("value");
        return value;
    }

    /// <summary>Only of an expense whose paid value was read; cashback is never proposed from a document.</summary>
    private static DraftDiscountOutput? ReadDiscount(Reading reading, string kind, decimal? value)
    {
        if (kind != Expense || value is null || reading.Proposal.Discount is not { Amount: > 0 } proposed ||
            MovementDiscount.KindOf(proposed.Kind) is not { } discountKind || discountKind == DiscountKind.Cashback)
        {
            return null;
        }

        reading.AiFields.Add("discount");
        return new DraftDiscountOutput(Cents(proposed.Amount), MovementDiscount.CodeOf(discountKind));
    }

    /// <summary>Kept as written; upper case is only for display.</summary>
    private static string? ReadName(Reading reading)
    {
        var name = reading.Proposal.Name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        if (!Sure(reading.Confidence.Name))
        {
            reading.Raised.Add(Warnings.LowConfidenceName);
            return null;
        }

        reading.AiFields.Add("name");
        return name.Length > 120 ? name[..120] : name;
    }

    private static string? ReadDescription(Reading reading)
    {
        if (string.IsNullOrWhiteSpace(reading.Proposal.Description))
        {
            return null;
        }

        var description = reading.Proposal.Description.Trim();
        reading.AiFields.Add("description");
        return description.Length > 500 ? description[..500] : description;
    }

    private static void CheckCurrency(Reading reading)
    {
        var currency = Documents.DocumentContents.CurrencyCode(reading.Proposal.Currency);
        if (currency.Length > 0 && !string.Equals(currency, reading.Context.Currency, StringComparison.OrdinalIgnoreCase))
        {
            reading.Raised.Add(Warnings.CurrencyMismatch);
        }
    }

    /// <summary>Only the active methods of this account are in the context.</summary>
    private static ContextPaymentMethod? ReadPaymentMethod(Reading reading)
    {
        var paymentMethod = Find(reading.Context.PaymentMethods, reading.Proposal.PaymentMethodId, x => x.Id);

        // an invoice payment needs card + month: the person picks it
        if (paymentMethod is null or { Kind: (int)PaymentMethodKind.InvoicePayment })
        {
            return null;
        }

        if (!Sure(reading.Confidence.PaymentMethod))
        {
            reading.Raised.Add(Warnings.LowConfidencePaymentMethod);
            return null;
        }

        reading.AiFields.Add("paymentMethod");
        return paymentMethod;
    }

    /// <summary>
    /// Date and status: an invoice due in the future is planned on the due date; otherwise realized on the payment or
    /// issue date.
    /// </summary>
    private static When ReadWhen(Reading reading, string documentType, ContextPaymentMethod? paymentMethod)
    {
        var today = reading.Context.Today;
        var issue = ParseDate(reading.Proposal.IssueDate, today, reading.Raised);
        var due = ParseDate(reading.Proposal.DueDate, today, reading.Raised);
        var paid = ParseDate(reading.Proposal.PaidDate, today, reading.Raised);

        var planned = documentType == Invoice && paid is null && due > today;
        var date = planned ? due : paid ?? issue ?? due;
        var status = planned ? Planned : Realized;
        if (date is not null && !Sure(reading.Confidence.Date))
        {
            date = null;
            reading.Raised.Add(Warnings.LowConfidenceDate);
        }

        DraftInvoiceOutput? invoice = null;
        var isCredit = paymentMethod is { Kind: (int)PaymentMethodKind.Credit };
        if (isCredit)
        {
            // status comes from the date (rule of the list), not from the AI
            status = date > today ? Planned : Realized;
            invoice = InvoiceOf(reading, date, paymentMethod!.ClosingDay);
        }

        if (date is not null)
        {
            reading.AiFields.Add("date");
            if (!isCredit)
            {
                reading.AiFields.Add("status");
            }
        }

        return new When(date, status, invoice);
    }

    private static DraftInvoiceOutput? InvoiceOf(Reading reading, DateOnly? date, int? closingDay)
    {
        if (date is not { } purchase || closingDay is not { } closing)
        {
            return null;
        }

        var period = InvoicePeriod.ForPurchase(purchase, closing);
        reading.AiFields.Add("invoice");
        return new DraftInvoiceOutput(period.Year, period.Month);
    }

    /// <summary>One subcategory of the right type, or lines that add up.</summary>
    private static Classification ReadClassification(Reading reading, string kind, string documentType, decimal? value)
    {
        var subCategory = Find(reading.Context.SubCategories, reading.Proposal.SubCategoryId, x => x.Id);
        if (subCategory is not null && subCategory.Type != kind)
        {
            subCategory = null;
        }

        var lines = ReadLines(reading, kind, documentType, value, ref subCategory);

        if (!Sure(reading.Confidence.Category) && (subCategory is not null || lines is not null))
        {
            reading.Raised.Add(Warnings.LowConfidenceCategory);
            return new Classification(null, null);
        }

        if (lines is not null)
        {
            reading.AiFields.Add("lines");
            return new Classification(null, lines);
        }

        if (subCategory is not null)
        {
            reading.AiFields.Add("subCategory");
        }

        return new Classification(subCategory, null);
    }

    /// <summary>The proposed lines when they add up; otherwise they are dropped and one of their subcategories is kept.</summary>
    private static List<DraftLineOutput>? ReadLines(Reading reading, string kind, string documentType, decimal? value,
        ref ContextSubCategory? subCategory)
    {
        if (reading.Proposal.Lines is not { Count: > 0 } proposed)
        {
            return null;
        }

        var resolved = proposed
            .Select(l => (Line: l, Sub: Find(reading.Context.SubCategories, l.SubCategoryId, x => x.Id)))
            .ToList();
        if (LinesAddUp(resolved, kind, documentType, value))
        {
            return resolved.Select(r => new DraftLineOutput(r.Line.Label?.Trim(), r.Sub is null ? null : Output(r.Sub), Cents(r.Line.Amount)))
                .ToList();
        }

        reading.Raised.Add(Warnings.LinesDiscarded);
        subCategory ??= resolved.Select(r => r.Sub).FirstOrDefault(s => s is not null && s.Type == kind);
        return null;
    }

    private static bool LinesAddUp(List<(ProposedLine Line, ContextSubCategory? Sub)> lines, string kind, string documentType, decimal? value)
    {
        // a payslip keeps its income items even without a subcategory (the person picks it in the review)
        var payslip = documentType == Payslip;
        return lines.Count is >= 2 and <= 20
               && value is not null
               && lines.All(r => r.Line.Amount > 0 && (r.Sub is null ? payslip : r.Sub.Type == kind))
               && lines.Sum(r => Cents(r.Line.Amount)) == value;
    }

    /// <summary>Gross (value + income lines) and the deductions, each one an expense "withheld at source".</summary>
    private static PayslipTotals ReadPayslip(Reading reading, string documentType, decimal? value)
    {
        var proposed = reading.Proposal.Withholdings ?? [];
        if (documentType != Payslip || (proposed.Count == 0 && reading.IgnoredDeductions == 0))
        {
            return new PayslipTotals(null, null, null);
        }

        var withholdings = proposed.Where(w => w.Amount > 0).Select(w => WithholdingOf(reading.Context, w)).ToList();
        decimal? netValue = reading.Proposal.NetAmount is > 0 ? Cents(reading.Proposal.NetAmount.Value) : null;
        if (value is null || netValue is null || value - withholdings.Sum(w => w.Value) - reading.IgnoredDeductions != netValue)
        {
            reading.Raised.Add(Warnings.PayslipTotalsMismatch);
        }

        DraftPaymentMethodOutput? method = null;
        var withheld = reading.Context.PaymentMethods.FirstOrDefault(m => m.Kind == (int)PaymentMethodKind.WithheldAtSource);
        if (withheld is null)
        {
            reading.Raised.Add(Warnings.NoWithheldMethod);
        }
        else
        {
            method = new DraftPaymentMethodOutput(withheld.Id.ToString(), withheld.Name, withheld.Kind);
        }

        reading.AiFields.Add("withholdings");
        return new PayslipTotals(withholdings, netValue, method);
    }

    /// <summary>
    /// A receipt paid with 2 or 3 different methods whose amounts add up to the total: all of it or nothing (a payment that
    /// cannot be read would shift the others). An invoice payment is never one of them.
    /// </summary>
    private static List<DraftPaymentOutput>? ReadPayments(Reading reading, string kind, decimal? total, ContextPaymentMethod? resolved)
    {
        // the date, status and invoice were read for the proposal's own method: the first payment must be that one
        if (kind != Expense || total is null || resolved is null || reading.Proposal.Payments is not { Count: >= 2 and <= 3 } proposed)
        {
            return null;
        }

        var rows = new List<DraftPaymentOutput>(proposed.Count);
        foreach (var item in proposed)
        {
            var method = Find(reading.Context.PaymentMethods, item.PaymentMethodId, x => x.Id);
            if (method is null or { Kind: (int)PaymentMethodKind.InvoicePayment or (int)PaymentMethodKind.WithheldAtSource } || item.Amount <= 0 ||
                rows.Any(r => r.PaymentMethod.Id == method.Id.ToString()))
            {
                return null;
            }

            rows.Add(new DraftPaymentOutput(new DraftPaymentMethodOutput(method.Id.ToString(), method.Name, method.Kind), Cents(item.Amount)));
        }

        if (rows.Sum(r => r.Value) != total || rows[0].PaymentMethod.Id != resolved.Id.ToString())
        {
            return null;
        }

        reading.AiFields.Add("payments");
        return rows;
    }

    /// <summary>All of the plan or nothing: a line that cannot be read would shift the others.</summary>
    private static List<DraftInstallmentOutput>? ReadInstallmentPlan(Reading reading, string kind)
    {
        if (kind != Expense || reading.Proposal.InstallmentPlan is not { Count: >= InstallmentPurchase.MinCount and <= InstallmentPurchase.MaxCount } proposed)
        {
            return null;
        }

        var rows = new List<DraftInstallmentOutput>(proposed.Count);
        foreach (var item in proposed)
        {
            if (item.Amount <= 0 ||
                !DateOnly.TryParseExact(item.Date?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                (rows.Count > 0 && DateOnly.FromDateTime(rows[^1].Date) > date))
            {
                return null;
            }

            rows.Add(new DraftInstallmentOutput(date.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc), Cents(item.Amount)));
        }

        reading.AiFields.Add("installmentPlan");
        return rows;
    }

    private static DraftWithholdingOutput WithholdingOf(ExtractionContext context, ProposedWithholding withholding)
    {
        var sub = Find(context.SubCategories, withholding.SubCategoryId, x => x.Id);
        return new DraftWithholdingOutput(
            string.IsNullOrWhiteSpace(withholding.Label) ? "—" : withholding.Label.Trim(),
            sub is { Type: Expense } ? Output(sub) : null,
            Cents(withholding.Amount));
    }

    internal static DraftSubCategoryOutput Output(ContextSubCategory s)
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
