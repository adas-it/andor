using Andor.Accounts.Domain.Accounts.Errors;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountDeleteCategoryTests
{
    [Fact]
    public async Task CustomWithoutMovements_IsDeletedWithItsSubCategories()
    {
        var f = await ClassificationFixture.CreateAsync();
        var category = f.CustomCategory();
        var sub = f.CustomSubCategory(category);

        var result = f.Account.DeleteCategory(category.Id, movementCount: 0, f.OwnerId);

        Assert.True(result.IsSuccess);
        Assert.True(category.IsDeleted);
        Assert.True(sub.IsDeleted);
        Assert.Contains(sub.Id.Value, f.Account.ModifiedSubCategoryIds);
    }

    [Fact]
    public async Task WithMovements_IsBlockedWithTheCount()
    {
        var f = await ClassificationFixture.CreateAsync();
        var category = f.CustomCategory();

        var result = f.Account.DeleteCategory(category.Id, movementCount: 12, f.OwnerId);

        var error = Assert.Single(result.Errors, e => e.Error.Equals(AccountErrorCode.HasMovements));
        Assert.Equal("12", error.Message);
        Assert.False(category.IsDeleted);
    }

    [Fact]
    public async Task Template_CannotBeDeleted()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.DeleteCategory(f.TemplateCategory.Id, 0, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.TemplateCannotBeDeleted));
        Assert.False(f.TemplateCategory.IsDeleted);
    }

    [Fact]
    public async Task DeletedName_CanBeReused()
    {
        var f = await ClassificationFixture.CreateAsync();
        var category = f.CustomCategory("Lazer");
        _ = f.Account.DeleteCategory(category.Id, 0, f.OwnerId);

        Assert.True(f.Account.CreateCustomCategory("Lazer", "", category.Type, f.OwnerId).IsSuccess);
    }
}
