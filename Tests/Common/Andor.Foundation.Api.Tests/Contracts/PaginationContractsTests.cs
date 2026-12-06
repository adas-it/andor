using Andor.Foundation.Contracts.Requests;
using Andor.Foundation.Contracts.Results;

namespace Andor.Foundation.Api.Tests.Contracts;

public class PaginationContractsTests
{
    private sealed record Page : PaginatedListOutput<string>
    {
        public Page(int page, int perPage, int total, IReadOnlyList<string> items)
            : base(page, perPage, total, items)
        {
        }
    }

    [Fact]
    public void PaginatedListInput_DefaultsToTheFirstPageOfTenAscending()
    {
        var input = new PaginatedListInput();

        input.Page.Should().Be(0);
        input.PerPage.Should().Be(10);
        input.Dir.Should().Be(SearchOrder.Asc);
        input.Search.Should().BeNull();
        input.Sort.Should().BeNull();
    }

    [Fact]
    public void PaginatedListOutput_Parameterless_IsEmpty()
    {
        var output = new PaginatedListOutput<string>();

        output.Items.Should().BeEmpty();
        output.CurrentPage.Should().Be(0);
        output.Total.Should().Be(0);
    }

    [Fact]
    public void PaginatedListOutput_ProtectedConstructor_CopiesTheItems()
    {
        var output = new Page(2, 5, 11, ["a", "b"]);

        output.CurrentPage.Should().Be(2);
        output.PerPage.Should().Be(5);
        output.Total.Should().Be(11);
        output.Items.Should().Equal("a", "b");
    }
}
