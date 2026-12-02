namespace Andor.Accounts.Domain.PaymentMethods;

/// <summary>
/// The amount of a card invoice as printed by the bank (spec dashboard §1, "Diferença da fatura do banco"). Optional,
/// one per (card, invoice month); when it is above the purchases recorded, the dashboard offers "Lançar diferença".
/// </summary>
public class CardInvoiceStatement
{
    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid CardId { get; private set; }
    public int Year { get; private set; }
    public int Month { get; private set; }
    public decimal Amount { get; private set; }
    public Guid UpdatedBy { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    protected CardInvoiceStatement()
    {
    }

    public static bool IsValidAmount(decimal amount) => amount >= 0 && decimal.Round(amount, 2) == amount && amount < 1_000_000_000;

    public static CardInvoiceStatement New(Guid accountId, Guid cardId, int year, int month, decimal amount, Guid userId, DateTime utcNow)
        => new()
        {
            Id = Guid.NewGuid(),
            AccountId = accountId,
            CardId = cardId,
            Year = year,
            Month = month,
            Amount = amount,
            UpdatedBy = userId,
            UpdatedAt = utcNow,
        };

    public void Change(decimal amount, Guid userId, DateTime utcNow)
    {
        Amount = amount;
        UpdatedBy = userId;
        UpdatedAt = utcNow;
    }
}
