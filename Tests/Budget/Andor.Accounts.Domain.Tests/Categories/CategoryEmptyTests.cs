using Andor.Accounts.Domain.Categories;
using Andor.Accounts.Domain.Categories.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Domain.Tests.Categories;

public class CategoryEmptyTests
{
    [Fact]
    public void Empty_ShouldBeAnEmptyTemplateCategory()
    {
        var empty = Category.Empty;

        Assert.Equal(CategoryId.Empty, empty.Id);
        Assert.Equal(Name.Empty, empty.Name);
        Assert.Null(empty.Description);
        Assert.Null(empty.Owner);
        Assert.True(empty.IsTemplate);
        Assert.Equal(MovementType.Undefined, empty.Type);
        Assert.Empty(empty.SubCategories);
        Assert.False(empty.IsDeleted);
    }

    [Fact]
    public void Empty_ShouldAlwaysBeTheSameInstance()
        => Assert.Same(Category.Empty, Category.Empty);
}
