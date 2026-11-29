using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountUpdateSubCategoryTests
{
    [Fact]
    public async Task Custom_RenamesAndMovesToAnotherCategoryOfTheSameType()
    {
        var f = await ClassificationFixture.CreateAsync();
        var leisure = f.CustomCategory("Lazer");
        var home = f.CustomCategory("Casa");
        var sub = f.CustomSubCategory(leisure, "Netflix");
        var pm = f.CustomPaymentMethod("Débito Inter");

        var result = f.Account.UpdateSubCategory(sub.Id, "Streaming", null, home.Id, pm.Id, f.OwnerId);

        Assert.True(result.IsSuccess);
        Assert.Equal("Streaming", sub.Name.Value);
        Assert.Equal(home.Id, sub.CategoryId);
        Assert.Equal(pm.Id, sub.DefaultPaymentMethodId);
    }

    [Fact]
    public async Task MovingToAnotherType_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();
        var expense = f.CustomCategory("Lazer");
        var income = f.CustomCategory("Salário", MovementType.MoneyDeposit);
        var sub = f.CustomSubCategory(expense);

        var result = f.Account.UpdateSubCategory(sub.Id, sub.Name, null, income.Id, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.SubCategoryTypeMismatch));
    }

    [Fact]
    public async Task MovingToAFullCategory_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();
        var full = f.CustomCategory("Cheia");
        for (var i = 0; i < Account.MaxSubCategoriesPerCategory; i++)
        {
            _ = f.CustomSubCategory(full, $"Item {i:00}");
        }

        var other = f.CustomCategory("Outra");
        var sub = f.CustomSubCategory(other, "Avulso");

        var result = f.Account.UpdateSubCategory(sub.Id, sub.Name, null, full.Id, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.SubCategoryLimitReached));
    }

    [Fact]
    public async Task Template_GetsNameAndSuggestionOverrides()
    {
        var f = await ClassificationFixture.CreateAsync();
        var pm = f.CustomPaymentMethod("Débito Inter");

        var result = f.Account.UpdateSubCategory(f.TemplateSubCategory.Id, "Mercado do bairro", null,
            f.TemplateCategory.Id, pm.Id, f.OwnerId);

        Assert.True(result.IsSuccess);
        var link = f.Account.SubCategories.Single(x => x.SubCategoryId == f.TemplateSubCategory.Id);
        Assert.Equal("Mercado do bairro", link.EffectiveName);
        Assert.Equal(pm.Id, link.EffectiveDefaultPaymentMethodId);
        Assert.Equal("supermarket", f.TemplateSubCategory.Name.Value);
        Assert.Null(f.TemplateSubCategory.DefaultPaymentMethodId);
    }

    [Fact]
    public async Task InactivePaymentMethod_CannotBeTheNewSuggestion()
    {
        var f = await ClassificationFixture.CreateAsync();
        var category = f.CustomCategory();
        var sub = f.CustomSubCategory(category);
        var pm = f.CustomPaymentMethod("Débito Inter");
        _ = f.Account.SetPaymentMethodActive(pm.Id, false, f.OwnerId);

        var result = f.Account.UpdateSubCategory(sub.Id, sub.Name, null, category.Id, pm.Id, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.SubCategoryPaymentMethodNotInAccount));
    }

    [Fact]
    public async Task TwentyFirstSubCategory_CannotBeCreated()
    {
        var f = await ClassificationFixture.CreateAsync();
        var category = f.CustomCategory();
        for (var i = 0; i < Account.MaxSubCategoriesPerCategory; i++)
        {
            _ = f.CustomSubCategory(category, $"Item {i:00}");
        }

        var result = f.Account.CreateCustomSubCategory("Mais um", Description.Empty, category, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.SubCategoryLimitReached));
    }
}
