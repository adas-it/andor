using Andor.Accounts.Application.Queries;
using Andor.Accounts.Application.Queries.Contracts;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CashFlows.Repositories;
using Andor.Accounts.Domain.FinancialMovements.Repositories;
using Andor.Accounts.Domain.Members;
using Andor.Authorizations.Domain;
using Andor.Foundation.Domain.ValuesObjects;
using Moq;

namespace Andor.Accounts.ComponentTests.Application;

/// <summary>Whoever asks for an account that does not exist, or is not a member of it, gets a failure and no data.</summary>
public class QueriesOfUnknownAccountsTests
{
    private readonly Mock<IAccountQueriesRepository> _repository = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();

    public QueriesOfUnknownAccountsTests()
    {
        _ = _currentUser.Setup(c => c.GetCurrentUser()).Returns(new ApplicationUser(Guid.NewGuid(), "Users", true, "TenantA"));
        _ = _repository.Setup(r => r.GetByIdAsync(It.IsAny<AccountId>(), It.IsAny<CancellationToken>())).ReturnsAsync((Account?)null);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Categories_OfAnUnknownAccount_FailWithTheAccessError()
    {
        var service = new AccountCategoriesQueriesService(_repository.Object, _currentUser.Object);

        var list = await service.GetByAccountIdAndCategoryAsync(new ListCategoriesQuery { AccountId = AccountId.New() }, Token);
        var one = await service.GetByAccountIdAndCategoryIdAsync(AccountId.New(),
            Andor.Accounts.Domain.Categories.ValueObjects.CategoryId.New(), Token);

        Assert.True(list.IsFailure);
        Assert.Null(list.Data);
        Assert.Equal(12224, Assert.Single(list.Errors).Code.Value);
        Assert.Equal(12224, Assert.Single(one.Errors).Code.Value);
    }

    [Fact]
    public async Task SubCategories_OfAnUnknownAccount_FailWithTheAccessError()
    {
        var service = new AccountSubCategoriesQueriesService(_repository.Object, _currentUser.Object);

        var list = await service.GetByAccountIdAndSubCategoryAsync(new ListSubCategoriesQuery { AccountId = AccountId.New() }, Token);
        var one = await service.GetByAccountIdAndSubCategoryIdAsync(AccountId.New(),
            Andor.Accounts.Domain.SubCategories.ValueObjects.SubCategoryId.New(), Token);

        Assert.Equal(12222, Assert.Single(list.Errors).Code.Value);
        Assert.Equal(12222, Assert.Single(one.Errors).Code.Value);
    }

    [Fact]
    public async Task PaymentMethods_OfAnUnknownAccount_FailWithTheAccessError()
    {
        var service = new AccountPaymentMethodQueriesService(_repository.Object, Mock.Of<IMemberProfileRepository>(), _currentUser.Object,
            new FixedClock());

        var list = await service.GetByAccountIdAndPaymentMethodAsync(new ListPaymentMethodsQuery { AccountId = AccountId.New() }, Token);
        var one = await service.GetByAccountIdAndPaymentMethodIdAsync(AccountId.New(),
            Andor.Accounts.Domain.PaymentMethods.ValueObjects.PaymentMethodId.New(), Token);

        Assert.Equal(12226, Assert.Single(list.Errors).Code.Value);
        Assert.Equal(12226, Assert.Single(one.Errors).Code.Value);
    }

    [Fact]
    public async Task AccountReportsAndInvites_OfAnUnknownAccount_ReturnNoData()
    {
        var service = new AccountQueriesService(_repository.Object, _currentUser.Object, Mock.Of<ICommandsCashFlowRepository>(),
            Mock.Of<IFinancialMovementQueriesRepository>(), Mock.Of<IMemberProfileRepository>(), TimeProvider.System);
        var id = AccountId.New();

        var account = await service.GetByIdAsync(id, Token);
        var invites = await service.GetInvitesAsync(id, Token);
        var cashFlow = await service.GetCashFlowAsync(id, Month.Load(3), new Year(2026), Token);
        var financial = await service.GetFinancialSummaryAsync(id, Month.Load(3), new Year(2026), Token);
        var categories = await service.GetCategorySummaryAsync(id, Month.Load(3), new Year(2026), Token);

        // Today these answers carry no error (so the API replies 204 No Content); what matters is that no data leaks.
        Assert.Null(account.Data);
        Assert.Null(invites.Data);
        Assert.Null(cashFlow.Data);
        Assert.Null(financial.Data);
        Assert.Null(categories.Data);
    }
}

internal sealed class FixedClock : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);
}
