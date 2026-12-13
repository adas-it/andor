using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;

namespace Andor.Accounts.Domain.Accounts;

/// <summary>
/// Links a payment method to the account. <see cref="IsActive"/> hides it from the movement and subcategory pickers
/// (history keeps it); <see cref="DisplayName"/> is the account's name for a template.
/// </summary>
public class AccountPaymentMethod
{
    public AccountPaymentMethod()
    {
    }

    public AccountPaymentMethod(Account account, PaymentMethod paymentMethod, int order)
    {
        Account = account;
        AccountId = account.Id;
        PaymentMethod = paymentMethod;
        PaymentMethodId = paymentMethod.Id;
        Order = order;
    }

    public AccountId AccountId { get; set; }
    public Account? Account { get; set; }
    public PaymentMethodId PaymentMethodId { get; set; }
    public PaymentMethod? PaymentMethod { get; set; }
    public int Order { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>First and last month in which it is used; see <see cref="ValidityPeriod"/>.</summary>
    public DateOnly? ValidFrom { get; set; }

    public DateOnly? ValidTo { get; set; }

    public string? DisplayName { get; set; }

    /// <summary>The payment method; throws when the link was loaded without it.</summary>
    public PaymentMethod RequiredPaymentMethod => PaymentMethod ?? throw new InvalidOperationException("The payment method link was loaded without its payment method.");

    public string EffectiveName => DisplayName ?? PaymentMethod?.Name?.Value ?? string.Empty;
}
