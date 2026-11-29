using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.MovementTypes;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountUpdateCategoryTests
{
    [Fact]
    public async Task Custom_IsEditedOnTheEntity()
    {
        var f = await ClassificationFixture.CreateAsync();
        var category = f.CustomCategory("Lazer");

        var result = f.Account.UpdateCategory(category.Id, "Diversão", "fins de semana", "Movie", "#BA68C8", f.OwnerId);

        Assert.True(result.IsSuccess);
        Assert.Equal("Diversão", category.Name.Value);
        Assert.Equal("Movie", category.Avatar);
        Assert.Equal("#BA68C8", category.Color);
        Assert.Contains(category.Id.Value, f.Account.ModifiedCategoryIds);
        Assert.Single(f.Account.Events.OfType<AccountClassificationChangedDomainEvent>());
    }

    [Fact]
    public async Task Template_GetsAnOverrideOnTheLink_AndTheTemplateStaysTheSame()
    {
        var f = await ClassificationFixture.CreateAsync();

        var result = f.Account.UpdateCategory(f.TemplateCategory.Id, "Mercado", null, "ShoppingCart", "#FFAB91", f.OwnerId);

        Assert.True(result.IsSuccess);
        var link = f.Account.Categories.Single(x => x.CategoryId == f.TemplateCategory.Id);
        Assert.Equal("Mercado", link.EffectiveName);
        Assert.Equal("ShoppingCart", link.EffectiveAvatar);
        Assert.Equal("feeding", f.TemplateCategory.Name.Value);
        Assert.Null(f.TemplateCategory.Avatar);
    }

    [Fact]
    public async Task RepeatedNameOfTheSameType_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();
        _ = f.CustomCategory("Lazer");
        var other = f.CustomCategory("Casa");

        var result = f.Account.UpdateCategory(other.Id, "lazer", null, null, null, f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.CategoryNameAlreadyExists));
    }

    [Fact]
    public async Task SameNameOfAnotherType_IsAccepted()
    {
        var f = await ClassificationFixture.CreateAsync();
        _ = f.CustomCategory("Outros", MovementType.MoneySpending);

        Assert.True(f.Account.CreateCustomCategory("Outros", "", MovementType.MoneyDeposit, f.OwnerId).IsSuccess);
    }

    [Fact]
    public async Task InvalidColor_Fails()
    {
        var f = await ClassificationFixture.CreateAsync();
        var category = f.CustomCategory();

        var result = f.Account.UpdateCategory(category.Id, "Lazer", null, null, "red", f.OwnerId);

        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.InvalidVisuals));
    }
}
