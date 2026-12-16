using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Foundation.Application.Queries;

namespace Andor.Accounts.Application.Queries.Contracts;

public record ListFinancialMovementsQuery : SearchInput
{
    public AccountId AccountId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }

    /// <summary>Who created the movement.</summary>
    public Guid? MemberId { get; set; }

    /// <summary><c>all</c> | <c>account</c> | <c>card</c> | <c>invoice_payment</c>.</summary>
    public string? Payment { get; set; }

    /// <summary><c>all</c> | <c>realized</c> | <c>planned</c>.</summary>
    public string? Status { get; set; }

    /// <summary><c>all</c> | <c>expense</c> | <c>income</c> | <c>transfer</c>.</summary>
    public string? Type { get; set; }

    /// <summary><c>none</c> | <c>edited_by_others</c> | <c>deleted</c>.</summary>
    public string? Audit { get; set; }

    /// <summary>Movements of the category (simple or by any split line).</summary>
    public Guid? CategoryId { get; set; }

    /// <summary>Movements of the subcategory (simple or by any split line).</summary>
    public Guid? SubCategoryId { get; set; }

    /// <summary>From this day (inclusive), inside the month of <see cref="Year"/>/<see cref="Month"/>.</summary>
    public DateOnly? DateFrom { get; set; }

    /// <summary>Until this day (inclusive), inside the month.</summary>
    public DateOnly? DateTo { get; set; }

    /// <summary>The value of the movement is at least this (the amount shown in the list).</summary>
    public decimal? MinValue { get; set; }

    public decimal? MaxValue { get; set; }

    /// <summary>Movements paid with this payment method (a card, for "Ver fatura").</summary>
    public Guid? CardId { get; set; }

    /// <summary>With <see cref="CardId"/>: the purchases of that invoice instead of the month of <see cref="Year"/>/<see cref="Month"/>.</summary>
    public int? InvoiceYear { get; set; }

    public int? InvoiceMonth { get; set; }
}
