using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Tests.Categories;
using Andor.Accounts.Domain.Tests.Currencies;
using Andor.Accounts.Domain.Tests.FinancialMovements;
using Andor.Accounts.Domain.Tests.PaymentMethods;
using Andor.Accounts.Domain.Tests.SubCategories;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.TestsUtil;
using Moq;

namespace Andor.Accounts.Domain.Tests.Accounts;

/// <summary>Plan limits of the billing owner (ADR-0010): only creating one more is blocked; nothing is ever removed.</summary>
public class AccountPlanLimitTests
{
    private readonly Mock<IAccountValidator> _validatorMock = AccountFixture.CreateDefaultValidator();

    private Task<(DomainResult, Account?)> NewBudget(LimitValue? limit, long ownedBudgets)
        => Account.NewAsync(AccountId.New(), GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(),
            CurrencyFixture.GetUsdCurrency(), Guid.NewGuid(), _validatorMock.Object, CancellationToken.None, limit, ownedBudgets);

    private static bool LimitReached(DomainResult result) => result.Errors.Any(e => e.Error == AccountErrorCode.PlanLimitReached);

    [Fact]
    public async Task NewBudget_BelowTheLimit_IsCreated()
    {
        var (result, account) = await NewBudget(new LimitValue(3), ownedBudgets: 2);

        Assert.True(result.IsSuccess);
        Assert.NotNull(account);
    }

    [Fact]
    public async Task NewBudget_AtTheLimit_IsRejected()
    {
        var (result, account) = await NewBudget(new LimitValue(3), ownedBudgets: 3);

        Assert.True(LimitReached(result));
        Assert.Null(account);
    }

    [Fact]
    public async Task NewBudget_Unlimited_IsCreated()
    {
        var (result, _) = await NewBudget(LimitValue.Unlimited, ownedBudgets: 10_000);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task NewBudget_WithoutAKnownLimit_IsNotBlocked()
    {
        var (result, _) = await NewBudget(null, ownedBudgets: 10_000);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Invite_CountsMembersAndPendingInvites()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);
        var owner = Assert.Single(account!.Members).UserId;
        var limit = new LimitValue(3);

        var first = account.InviteMemberByEmail(new Email("a@example.com"), PermissionType.Editor, owner, limit);
        var second = account.InviteMemberByEmail(new Email("b@example.com"), PermissionType.Editor, owner, limit);
        account.ResetNotifications();
        var third = account.InviteMemberByEmail(new Email("c@example.com"), PermissionType.Editor, owner, limit);

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.True(LimitReached(third), "owner + 2 pending invites already use the 3 seats");
        Assert.Equal(3, account.MemberSeatCount);
    }

    [Fact]
    public async Task LoweredLimit_KeepsEveryMember_ButBlocksNewOnes()
    {
        var (account, ownerId, _) = await AccountFixture.CreateAccountWithAdditionalMemberAsync(PermissionType.Viewer, _validatorMock, TestContext.Current.CancellationToken);

        var result = account.InviteMemberByEmail(new Email("new@example.com"), PermissionType.Viewer, ownerId, new LimitValue(1));

        Assert.True(LimitReached(result));
        Assert.Equal(2, account.Members.Count);
    }

    [Fact]
    public async Task CustomCategories_AreLimited_TemplatesDoNotCount()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);
        var owner = Assert.Single(account!.Members).UserId;
        var limit = new LimitValue(1);

        var first = account.CreateCustomCategory(new Name("Groceries"), new Description("Food"), MovementType.MoneySpending, owner, limit);
        var second = account.CreateCustomCategory(new Name("Travel"), new Description("Trips"), MovementType.MoneySpending, owner, limit);

        Assert.True(first.IsSuccess);
        Assert.True(LimitReached(second));
        Assert.Equal(1, account.CustomCategoryCount);
    }

    [Theory]
    [InlineData(99, true)]
    [InlineData(100, false)]
    public async Task MonthlyTransactions_AreLimitedByTheMovementsAlreadyInThatMonth(long alreadyInMonth, bool allowed)
    {
        var ownerId = Guid.NewGuid();
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock, ownerUserId: ownerId, cancellationToken: TestContext.Current.CancellationToken);
        var paymentMethod = PaymentMethodFixture.GetTemplatePaymentMethod(name: "Credit Card");
        var category = CategoryFixture.GetTemplateCategory(name: "Food");
        var subCategory = SubCategoryFixture.GetTemplateSubCategory(name: "Groceries", category: category);
        Assert.True(account!.AddTemplatePaymentMethod(paymentMethod, ownerId).IsSuccess);
        Assert.True(account.AddTemplateCategory(category, ownerId).IsSuccess);
        Assert.True(account.AddTemplateSubCategory(subCategory, ownerId).IsSuccess);
        var movement = FinancialMovementFixture.CreateFinancialMovement(date: DateTime.UtcNow, description: "Shopping",
            subCategory: subCategory, paymentMethod: paymentMethod, account: account, value: 10m);

        var result = account.AddFinancialMovement(movement, ownerId, new LimitValue(100), alreadyInMonth);

        Assert.Equal(allowed, result.IsSuccess);
        Assert.Equal(!allowed, LimitReached(result));
    }

    [Fact]
    public async Task ResetNotifications_LetsTheNextCommandSucceedAfterAFailure()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);
        var owner = Assert.Single(account!.Members).UserId;
        _ = account.CreateCustomCategory(new Name("Groceries"), new Description("Food"), MovementType.MoneySpending, owner, new LimitValue(0));

        account.ResetNotifications();
        var next = account.CreateCustomCategory(new Name("Groceries"), new Description("Food"), MovementType.MoneySpending, owner, new LimitValue(5));

        Assert.True(next.IsSuccess);
    }
}
