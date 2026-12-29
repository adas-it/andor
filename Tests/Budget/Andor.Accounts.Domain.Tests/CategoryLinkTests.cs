using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CategoryLinks;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using FluentAssertions;

namespace Andor.Accounts.Domain.Tests;

public class CategoryLinkTests
{
    [Fact]
    public void BuildSet_Succeeds_WhenSingleAssetAndGoalLinksAreValid()
    {
        var accountId = AccountId.New();
        var subId = SubCategoryId.New();
        var assetId = Guid.NewGuid();
        var goalId = Guid.NewGuid();

        var (result, links) = CategoryLink.BuildSet(
            accountId,
            [new CategoryLinkValues(null, subId, assetId, goalId, 500m)],
            new HashSet<SubCategoryId> { subId },
            new Dictionary<SubCategoryId, decimal> { [subId] = 500m });

        result.IsSuccess.Should().BeTrue();
        links.Should().ContainSingle();
        links[0].AssetId.Should().Be(assetId);
        links[0].GoalId.Should().Be(goalId);
        links[0].PlannedMonthlyAmount.Should().Be(500m);
    }

    [Fact]
    public void BuildSet_Fails_WhenNeitherAssetNorGoalIsProvided()
    {
        var accountId = AccountId.New();
        var subId = SubCategoryId.New();

        var (result, _) = CategoryLink.BuildSet(
            accountId,
            [new CategoryLinkValues(null, subId, null, null, null)],
            new HashSet<SubCategoryId> { subId },
            new Dictionary<SubCategoryId, decimal>());

        result.IsFailure.Should().BeTrue();
        result.Errors.Should().Contain(e => e.Error.Equals(AccountErrorCode.CategoryLinkInvalid));
    }

    [Fact]
    public void BuildSet_EnforcesPlannedMonthlySum_WhenSubCategorySplitsAcrossMultipleAssets()
    {
        var accountId = AccountId.New();
        var subId = SubCategoryId.New();
        var assetA = Guid.NewGuid();
        var assetB = Guid.NewGuid();

        var (mismatch, mismatchLinks) = CategoryLink.BuildSet(
            accountId,
            [
                new CategoryLinkValues(null, subId, assetA, null, 300m),
                new CategoryLinkValues(null, subId, assetB, null, 150m),
            ],
            new HashSet<SubCategoryId> { subId },
            new Dictionary<SubCategoryId, decimal> { [subId] = 500m });

        mismatch.IsSuccess.Should().BeTrue();
        mismatchLinks.Should().HaveCount(2);
        mismatch.Warnings.Should().Contain(w => w.Error.Equals(AccountErrorCode.CategoryLinkDistributionMismatch));

        var (match, links) = CategoryLink.BuildSet(
            accountId,
            [
                new CategoryLinkValues(null, subId, assetA, null, 300m),
                new CategoryLinkValues(null, subId, assetB, null, 200m),
            ],
            new HashSet<SubCategoryId> { subId },
            new Dictionary<SubCategoryId, decimal> { [subId] = 500m });

        match.IsSuccess.Should().BeTrue();
        match.Warnings.Should().BeEmpty();
        links.Should().HaveCount(2);
    }
}
