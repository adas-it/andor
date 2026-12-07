using Andor.Accounts.Domain.Accounts;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class DefaultClassificationOrderTests
{
    private static readonly Guid FinancialIncome = new("6bb017a1-7e65-4d38-a7bb-347e25c656f3");
    private static readonly Guid Feeding = new("cc1b00df-79fc-4058-915e-81c9eb2ba76e");
    private static readonly Guid Habitation = new("271dd7e2-80c9-4d66-94f5-75e74dc90bc8");
    private static readonly Guid Supermarket = new("c24acdb1-2897-48cf-bb9e-c5531493817b");
    private static readonly Guid Rent = new("099f8f85-830c-4711-bedf-3f8bcb6e608f");

    [Fact]
    public void DefaultsFollowTheReferenceOrder_AndAnythingElseComesAfter()
    {
        Assert.Equal(0, DefaultClassificationOrder.OfCategory(FinancialIncome));
        Assert.True(DefaultClassificationOrder.OfCategory(Feeding) < DefaultClassificationOrder.OfCategory(Habitation));
        Assert.True(DefaultClassificationOrder.OfSubCategory(Supermarket) < DefaultClassificationOrder.OfSubCategory(Rent));
        Assert.Equal(int.MaxValue, DefaultClassificationOrder.OfCategory(Guid.NewGuid()));
    }
}
