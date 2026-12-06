namespace Andor.Accounts.Application.Interfaces;

/// <summary>
/// The parts of the <see cref="Andor.Accounts.Domain.Accounts.Account"/> a read needs. The scalar fields (name, start month,
/// billing owner...) are always loaded; a part that is not asked for stays empty on the returned account.
/// </summary>
[Flags]
public enum AccountParts
{
    /// <summary>Only the account's own fields.</summary>
    None = 0,

    /// <summary>The currency.</summary>
    Currency = 1,

    /// <summary>The members with their roles.</summary>
    Members = 2,

    /// <summary>The invites.</summary>
    Invites = 4,

    /// <summary>The category links with their categories.</summary>
    Categories = 8,

    /// <summary>The subcategory links with their subcategories and categories.</summary>
    SubCategories = 16,

    /// <summary>The payment method links with their payment methods.</summary>
    PaymentMethods = 32,

    /// <summary>Everything the movement output builder reads (names, icons, colors and payment methods of the account).</summary>
    Classification = Currency | Categories | SubCategories | PaymentMethods,
}
