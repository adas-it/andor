using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.PaymentMethods;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountSetPaymentMethodActiveTests
{
    [Fact]
    public async Task Deactivate_ThenActivate()
    {
        var f = await ClassificationFixture.CreateAsync();
        var pm = f.CustomPaymentMethod("Débito Inter");

        Assert.True(f.Account.SetPaymentMethodActive(pm.Id, false, f.OwnerId).IsSuccess);
        Assert.False(f.Account.PaymentMethods.Single(x => x.PaymentMethodId == pm.Id).IsActive);
        Assert.True(f.Account.SetPaymentMethodActive(pm.Id, true, f.OwnerId).IsSuccess);
        Assert.True(f.Account.PaymentMethods.Single(x => x.PaymentMethodId == pm.Id).IsActive);
    }

    [Fact]
    public async Task Template_CanBeDeactivatedForTheAccount()
        => Assert.True((await ClassificationFixture.CreateAsync()) is var f &&
                       f.Account.SetPaymentMethodActive(f.TemplatePaymentMethod.Id, false, f.OwnerId).IsSuccess);

    [Fact]
    public async Task InvoicePayment_CannotBeDeactivated()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.SetPaymentMethodActive(f.InvoicePayment.Id, false, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.PaymentMethodLocked));
    }
}

public class AccountDeletePaymentMethodTests
{
    [Fact]
    public async Task Unused_IsDeleted_AndSuggestionsAreCleared()
    {
        var f = await ClassificationFixture.CreateAsync();
        var pm = f.CustomPaymentMethod("Débito Inter");
        var sub = f.CustomSubCategory(f.CustomCategory(), suggestion: pm);

        var result = f.Account.DeletePaymentMethod(pm.Id, usageCount: 0, f.OwnerId);

        Assert.True(result.IsSuccess);
        Assert.True(pm.IsDeleted);
        Assert.Null(sub.DefaultPaymentMethodId);
        Assert.Contains(sub.Id.Value, f.Account.ModifiedSubCategoryIds);
    }

    [Fact]
    public async Task TemplateSuggestionOverride_IsCleared()
    {
        var f = await ClassificationFixture.CreateAsync();
        var pm = f.CustomPaymentMethod("Débito Inter");
        _ = f.Account.UpdateSubCategory(f.TemplateSubCategory.Id, f.TemplateSubCategory.Name, null, f.TemplateCategory.Id, pm.Id, f.OwnerId);

        _ = f.Account.DeletePaymentMethod(pm.Id, 0, f.OwnerId);

        Assert.Null(f.Account.SubCategories.Single(x => x.SubCategoryId == f.TemplateSubCategory.Id).EffectiveDefaultPaymentMethodId);
    }

    [Fact]
    public async Task Used_IsBlockedWithTheCount()
    {
        var f = await ClassificationFixture.CreateAsync();
        var pm = f.CustomPaymentMethod("Débito Inter");

        var result = f.Account.DeletePaymentMethod(pm.Id, 31, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.HasMovements) && e.Message == "31");
    }

    [Fact]
    public async Task TemplateAndLocked_CannotBeDeleted()
    {
        var f = await ClassificationFixture.CreateAsync();

        Assert.Contains(f.Account.DeletePaymentMethod(f.TemplatePaymentMethod.Id, 0, f.OwnerId).Errors,
            e => e.Error.Equals(AccountErrorCode.TemplateCannotBeDeleted));
        f.Reset();
        Assert.Contains(f.Account.DeletePaymentMethod(f.InvoicePayment.Id, 0, f.OwnerId).Errors,
            e => e.Error.Equals(AccountErrorCode.PaymentMethodLocked));
    }

    [Fact]
    public async Task DeletedCard_FreesItsName()
    {
        var f = await ClassificationFixture.CreateAsync();
        var card = f.CustomPaymentMethod("Nubank", PaymentMethodKind.Credit, new CreditCardDetails(18, 25, null, null, null));
        _ = f.Account.DeletePaymentMethod(card.Id, 0, f.OwnerId);

        Assert.NotNull(f.CustomPaymentMethod("Nubank"));
    }
}
