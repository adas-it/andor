using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Moq;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountCreateCustomSubCategoryTests
{
    private readonly Mock<IAccountValidator> _validatorMock = AccountFixture.CreateDefaultValidator();

    private async Task<(Account account, Guid ownerId, Category food, Category home)> AccountWithCategoriesAsync()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock);
        var ownerId = account!.Members.First().UserId;
        _ = account.CreateCustomCategory("Food", "Food", MovementType.MoneySpending, ownerId);
        _ = account.CreateCustomCategory("Home", "Home", MovementType.MoneySpending, ownerId);
        var food = account.Categories.Single(x => x.Category?.Name == "Food").Category;
        var home = account.Categories.Single(x => x.Category?.Name == "Home").Category;
        Assert.NotNull(food);
        Assert.NotNull(home);
        return (account, ownerId, food, home);
    }

    [Fact]
    public async Task CreateCustomSubCategory_WithGivenId_UsesIt()
    {
        var (account, ownerId, food, _) = await AccountWithCategoriesAsync();
        var id = SubCategoryId.New();

        var result = account.CreateCustomSubCategory("Bakery", Description.Empty, food, null, ownerId, id);

        Assert.True(result.IsSuccess);
        Assert.Contains(account.SubCategories, x => x.SubCategoryId == id);
    }

    [Fact]
    public async Task CreateCustomSubCategory_WithoutDescription_Succeeds()
    {
        var (account, ownerId, food, _) = await AccountWithCategoriesAsync();

        var result = account.CreateCustomSubCategory("Bakery", Description.Empty, food, null, ownerId);

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData("Bakery")]
    [InlineData("bakery")]
    [InlineData("  BAKERY ")]
    public async Task CreateCustomSubCategory_SameNameInSameCategory_Fails(string name)
    {
        var (account, ownerId, food, _) = await AccountWithCategoriesAsync();
        _ = account.CreateCustomSubCategory("Bakery", Description.Empty, food, null, ownerId);
        account.ResetNotifications();

        var result = account.CreateCustomSubCategory(name, Description.Empty, food, null, ownerId);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.SubCategoryNameAlreadyExists));
        Assert.Single(account.SubCategories);
    }

    [Fact]
    public async Task CreateCustomSubCategory_SameNameInAnotherCategory_Succeeds()
    {
        var (account, ownerId, food, home) = await AccountWithCategoriesAsync();
        _ = account.CreateCustomSubCategory("Others", Description.Empty, food, null, ownerId);

        var result = account.CreateCustomSubCategory("Others", Description.Empty, home, null, ownerId);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, account.SubCategories.Count);
    }

    [Fact]
    public async Task CreateCustomSubCategory_SameNameAsADeletedOne_Succeeds()
    {
        var (account, ownerId, food, _) = await AccountWithCategoriesAsync();
        _ = account.CreateCustomSubCategory("Bakery", Description.Empty, food, null, ownerId);
        _ = account.SubCategories.Single().RequiredSubCategory.SoftDelete();

        var result = account.CreateCustomSubCategory("Bakery", Description.Empty, food, null, ownerId);

        Assert.True(result.IsSuccess);
    }
}
