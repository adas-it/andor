using Andor.Accounts.Domain.Accounts.Errors;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountDeleteSubCategoryTests
{
    [Fact]
    public async Task CustomWithoutMovements_IsSoftDeleted()
    {
        var f = await ClassificationFixture.CreateAsync();
        var sub = f.CustomSubCategory(f.CustomCategory());

        var result = f.Account.DeleteSubCategory(sub.Id, 0, f.OwnerId);

        Assert.True(result.IsSuccess);
        Assert.True(sub.IsDeleted);
    }

    [Fact]
    public async Task WithMovements_IsBlocked()
    {
        var f = await ClassificationFixture.CreateAsync();
        var sub = f.CustomSubCategory(f.CustomCategory());

        var result = f.Account.DeleteSubCategory(sub.Id, 3, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.HasMovements) && e.Message == "3");
        Assert.False(sub.IsDeleted);
    }

    [Fact]
    public async Task WithMovementsOnlyInTheTrash_IsBlockedWithTheirNumber()
    {
        var f = await ClassificationFixture.CreateAsync();
        var sub = f.CustomSubCategory(f.CustomCategory());

        var result = f.Account.DeleteSubCategory(sub.Id, 0, f.OwnerId, 2);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.HasTrashedMovements) && e.Message == "2");
        Assert.False(sub.IsDeleted);
    }

    [Fact]
    public async Task Template_CannotBeDeleted()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.DeleteSubCategory(f.TemplateSubCategory.Id, 0, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.TemplateCannotBeDeleted));
    }
}
