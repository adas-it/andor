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

    /// <summary><c>none</c> | <c>edited_by_others</c> | <c>deleted</c>.</summary>
    public string? Audit { get; set; }
}
