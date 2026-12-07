using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountSetCategoryActiveTests
{
    [Fact]
    public async Task Template_IsDeactivatedOnlyOnTheLink_ThenActivated()
    {
        var f = await ClassificationFixture.CreateAsync();
        var id = f.TemplateCategory.Id;

        Assert.True(f.Account.SetCategoryActive(id, false, f.OwnerId).IsSuccess);
        Assert.False(f.Account.Categories.Single(x => x.CategoryId == id).IsActive);
        Assert.Contains(id.Value, f.Account.ModifiedCategoryIds);
        Assert.True(f.Account.SetCategoryActive(id, true, f.OwnerId).IsSuccess);
        Assert.True(f.Account.Categories.Single(x => x.CategoryId == id).IsActive);
    }

    [Fact]
    public async Task UnknownCategory_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.SetCategoryActive(CategoryId.New(), false, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.CategoryNotFound));
    }
}

public class AccountSetSubCategoryActiveTests
{
    [Fact]
    public async Task Template_IsDeactivatedOnlyOnTheLink_ThenActivated()
    {
        var f = await ClassificationFixture.CreateAsync();
        var id = f.TemplateSubCategory.Id;

        Assert.True(f.Account.SetSubCategoryActive(id, false, f.OwnerId).IsSuccess);
        Assert.False(f.Account.SubCategories.Single(x => x.SubCategoryId == id).IsActive);
        Assert.Contains(id.Value, f.Account.ModifiedSubCategoryIds);
        Assert.True(f.Account.SetSubCategoryActive(id, true, f.OwnerId).IsSuccess);
        Assert.True(f.Account.SubCategories.Single(x => x.SubCategoryId == id).IsActive);
    }

    [Fact]
    public async Task UnknownSubCategory_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.SetSubCategoryActive(SubCategoryId.New(), false, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.SubCategoryNotFound));
    }
}
