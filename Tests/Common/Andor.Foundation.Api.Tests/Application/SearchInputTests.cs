using Andor.Foundation.Application.Queries;

namespace Andor.Foundation.Api.Tests.Application;

public class SearchInputTests
{
    [Fact]
    public void Constructor_WithoutValues_UsesTheDefaults()
    {
        var input = new SearchInput(null, null, null, null, null);

        input.Page.Should().Be(0);
        input.PerPage.Should().Be(10);
        input.Order.Should().Be(SearchOrder.Asc);
        input.Search.Should().BeNull();
        input.OrderBy.Should().BeNull();
    }

    [Fact]
    public void Constructor_WithValues_KeepsThem()
    {
        var input = new SearchInput(3, 25, "rent", "Title", SearchOrder.Desc);

        input.Page.Should().Be(3);
        input.PerPage.Should().Be(25);
        input.Search.Should().Be("rent");
        input.OrderBy.Should().Be("Title");
        input.Order.Should().Be(SearchOrder.Desc);
    }

    [Fact]
    public void Normalize_FixesNegativePageNonPositivePageSizeAndUndefinedOrder()
    {
        var input = new SearchInput { Page = -4, PerPage = 0, Order = SearchOrder.Undefined };

        input.Normalize();

        input.Page.Should().Be(0);
        input.PerPage.Should().Be(10);
        input.Order.Should().Be(SearchOrder.Asc);
    }

    [Fact]
    public void Normalize_LeavesValidValuesAlone()
    {
        var input = new SearchInput { Page = 2, PerPage = 50, Order = SearchOrder.Desc };

        input.Normalize();

        input.Page.Should().Be(2);
        input.PerPage.Should().Be(50);
        input.Order.Should().Be(SearchOrder.Desc);
    }

    [Fact]
    public void SearchOutput_KeepsItsParts()
    {
        var output = new SearchOutput<string>(1, 10, 42, ["a", "b"]);

        output.CurrentPage.Should().Be(1);
        output.PerPage.Should().Be(10);
        output.Total.Should().Be(42);
        output.Items.Should().Equal("a", "b");
    }
}
