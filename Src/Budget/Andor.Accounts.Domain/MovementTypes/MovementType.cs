using Andor.Foundation.Domain;

namespace Andor.Accounts.Domain.MovementTypes;

public record MovementType : Enumeration<int>
{
    private MovementType(int key, string name) : base(key, name)
    {
    }

    public static readonly MovementType Undefined = new(0, "undefined");
    public static readonly MovementType MoneyDeposit = new(1, "money-deposit");
    public static readonly MovementType MoneySpending = new(2, "money-spending");

    /// <summary>
    /// Neither income nor expense (spec transferencias): a card cash advance enters the balance and the card's invoice.
    /// Movements only; a category is always income or expense (<see cref="IsCategoryType"/>).
    /// </summary>
    public static readonly MovementType Transfer = new(3, "transfer");

    /// <summary>The types a category (and so a subcategory) can have.</summary>
    public bool IsCategoryType => this == MoneyDeposit || this == MoneySpending;
}
