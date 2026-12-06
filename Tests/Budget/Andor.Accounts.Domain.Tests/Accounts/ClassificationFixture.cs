using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Domain.Tests.Categories;
using Andor.Accounts.Domain.Tests.Currencies;
using Andor.Accounts.Domain.Tests.SubCategories;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

/// <summary>An account with a template expense category/subcategory/payment method and custom ones to edit.</summary>
internal sealed class ClassificationFixture
{
    public Account Account { get; private init; } = null!;
    public Guid OwnerId { get; private init; }
    public Category TemplateCategory { get; private init; } = null!;
    public SubCategory TemplateSubCategory { get; private init; } = null!;
    public PaymentMethod TemplatePaymentMethod { get; private init; } = null!;
    public PaymentMethod InvoicePayment { get; private init; } = null!;

    public static async Task<ClassificationFixture> CreateAsync(Currency? currency = null)
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(currency: currency ?? CurrencyFixture.GetBrlCurrency());
        var ownerId = account!.Members.First().UserId;

        var templateCategory = CategoryFixture.GetTemplateCategory(name: "feeding", type: MovementType.MoneySpending);
        var (_, templatePm) = PaymentMethod.New(PaymentMethodId.New(), "payment_method_a_cash", Description.Empty,
            PaymentMethodKind.Cash, null);
        var (_, invoicePayment) = PaymentMethod.New(PaymentMethodId.New(), "payment_method_invoice_payment", Description.Empty,
            PaymentMethodKind.InvoicePayment, null);
        var templateSub = SubCategoryFixture.GetTemplateSubCategory(name: "supermarket", category: templateCategory);

        _ = account.AddTemplateCategory(templateCategory, ownerId);
        _ = account.AddTemplatePaymentMethod(templatePm!, ownerId);
        _ = account.AddTemplatePaymentMethod(invoicePayment!, ownerId);
        _ = account.AddTemplateSubCategory(templateSub, ownerId);
        account.ClearEvents();
        account.ClearModifiedClassification();

        return new ClassificationFixture
        {
            Account = account,
            OwnerId = ownerId,
            TemplateCategory = templateCategory,
            TemplateSubCategory = templateSub,
            TemplatePaymentMethod = templatePm!,
            InvoicePayment = invoicePayment!,
        };
    }

    public Category CustomCategory(string name = "Lazer", MovementType? type = null)
    {
        Assert.True(Account.CreateCustomCategory(name, "", type ?? MovementType.MoneySpending, OwnerId).IsSuccess);
        return Account.Categories.Last().Category!;
    }

    public SubCategory CustomSubCategory(Category category, string name = "Cinema", PaymentMethod? suggestion = null)
    {
        var result = Account.CreateCustomSubCategory(name, Description.Empty, category, suggestion, OwnerId);
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(e => e.Message)));
        return Account.SubCategories.Last().RequiredSubCategory;
    }

    public PaymentMethod CustomPaymentMethod(string name = "Nubank", PaymentMethodKind kind = PaymentMethodKind.Debit,
        CreditCardDetails? card = null)
    {
        var result = Account.CreateCustomPaymentMethod(name, Description.Empty, kind, card, null, OwnerId);
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(e => e.Message)));
        return Account.PaymentMethods.Last().RequiredPaymentMethod;
    }

    public void Reset() => Account.ResetNotifications();
}
