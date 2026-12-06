using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountClassificationRulesTests
{
    [Fact]
    public async Task UpdatingAnUnknownCategory_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.UpdateCategory(CategoryId.New(), "Lazer", null, null, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.CategoryNotFound));
    }

    [Fact]
    public async Task DeletingAnUnknownCategory_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.DeleteCategory(CategoryId.New(), movementCount: 0, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.CategoryNotFound));
    }

    [Fact]
    public async Task UpdatingASubCategoryToAnUnknownCategory_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();
        var sub = f.CustomSubCategory(f.CustomCategory("Lazer"), "Cinema");

        var result = f.Account.UpdateSubCategory(sub.Id, sub.Name, null, CategoryId.New(), null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.SubCategoryNotFound));
        Assert.Equal("Cinema", sub.Name.Value);
    }

    [Fact]
    public async Task DeletingAnUnknownSubCategory_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.DeleteSubCategory(SubCategoryId.New(), movementCount: 0, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.SubCategoryNotFound));
    }

    [Fact]
    public async Task ATemplateSubCategory_CannotMoveToAnotherCategory()
    {
        var f = await ClassificationFixture.CreateAsync();
        var other = f.CustomCategory("Outra");

        var result = f.Account.UpdateSubCategory(f.TemplateSubCategory.Id, "Mercado", null, other.Id, null, f.OwnerId);

        Assert.True(result.IsFailure);
        Assert.Equal(f.TemplateCategory.Id, f.TemplateSubCategory.CategoryId);
    }

    [Fact]
    public async Task RenamingASubCategoryToANameAlreadyInTheCategory_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();
        var category = f.CustomCategory("Lazer");
        _ = f.CustomSubCategory(category, "Cinema");
        var theatre = f.CustomSubCategory(category, "Teatro");

        var result = f.Account.UpdateSubCategory(theatre.Id, "cinema", null, category.Id, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.SubCategoryNameAlreadyExists));
        Assert.Equal("Teatro", theatre.Name.Value);
    }

    [Fact]
    public async Task UpdatingAnUnknownPaymentMethod_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.UpdatePaymentMethod(PaymentMethodId.New(), "Pix", null, null, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.PaymentMethodNotFound));
    }

    [Fact]
    public async Task DeactivatingOrDeletingAnUnknownPaymentMethod_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();

        var deactivate = f.Account.SetPaymentMethodActive(PaymentMethodId.New(), false, f.OwnerId);
        var delete = f.Account.DeletePaymentMethod(PaymentMethodId.New(), usageCount: 0, f.OwnerId);

        Assert.Contains(deactivate.Errors, e => e.Error.Equals(AccountErrorCode.PaymentMethodNotFound));
        Assert.Contains(delete.Errors, e => e.Error.Equals(AccountErrorCode.PaymentMethodNotFound));
    }

    [Fact]
    public async Task TheInvoicePaymentMethod_IsLockedAgainstRenaming()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.UpdatePaymentMethod(f.InvoicePayment.Id, "Custom name", null, null, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.PaymentMethodLocked));
    }

    [Fact]
    public async Task RenamingAPaymentMethodToAnExistingName_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();
        _ = f.CustomPaymentMethod("Nubank");
        var inter = f.CustomPaymentMethod("Inter");

        var result = f.Account.UpdatePaymentMethod(inter.Id, "NUBANK", null, null, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.PaymentMethodNameAlreadyExists));
        Assert.Equal("Inter", inter.Name.Value);
    }

    [Fact]
    public async Task ACategoryWithAnInvalidIcon_IsRejected()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.CreateCustomCategory("Viagens", "", MovementType.MoneySpending, f.OwnerId,
            avatar: "not an icon!");

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.InvalidVisuals));
        Assert.DoesNotContain(f.Account.Categories, c => c.Category!.Name.Value == "Viagens");
    }
}
