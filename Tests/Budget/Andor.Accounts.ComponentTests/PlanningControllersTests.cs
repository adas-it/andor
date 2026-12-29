using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Planning;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Contracts.Planning;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.RestApi;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Entitlements;
using Andor.Authorizations.Domain.Permissions;
using Andor.Foundation.Contracts.Results;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace Andor.Accounts.ComponentTests;

public class PlanningControllersTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static bool MemberOf(IActionResult result)
        => ((DefaultResponse<PlanningMemberOutput>)((OkObjectResult)result).Value!).Data!.IsMember;

    [Fact]
    public async Task AccountCategoryLinksController_GetAndSave_DelegateToService()
    {
        var accountId = Guid.NewGuid();
        var service = new Mock<ICategoryLinksService>();
        var output = new CategoryLinksOutput(2026, 3, []);
        _ = service.Setup(x => x.GetAsync(AccountId.Load(accountId), It.IsAny<int>(), It.IsAny<int>(), Token))
            .ReturnsAsync(ApplicationResult<CategoryLinksOutput?>.Success(Data: output));
        _ = service.Setup(x => x.SaveAsync(AccountId.Load(accountId), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<SaveCategoryLinksInput>(), Token))
            .ReturnsAsync(ApplicationResult<CategoryLinksOutput?>.Success(Data: output));

        var controller = new AccountCategoryLinksController(service.Object);

        (await controller.Get(accountId, 2026, 3, Token)).Should().BeOfType<OkObjectResult>();
        (await controller.Get(accountId, null, null, Token)).Should().BeOfType<OkObjectResult>();
        (await controller.Save(accountId, 2026, 3, new SaveCategoryLinksInput([]), Token)).Should().BeOfType<OkObjectResult>();
        (await controller.Save(accountId, null, null, new SaveCategoryLinksInput([]), Token)).Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task PlanningSupportController_AllEndpoints_WorkAsExpected()
    {
        var accountId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var billingOwnerId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var user = new ApplicationUser(userId, "Users", true, "TenantA");

        var permissions = new Mock<IMemberPermissions>();
        var accounts = new Mock<IAccountQueriesRepository>();
        var entitlements = new Mock<IEntitlementService>();
        var planning = new Mock<IPlanningSupportService>();
        var currentUser = new Mock<ICurrentUserService>();
        _ = currentUser.Setup(x => x.GetCurrentUser()).Returns(user);

        var controller = new PlanningSupportController(
            permissions.Object, accounts.Object, entitlements.Object, planning.Object, currentUser.Object);

        // Non-member
        _ = permissions.Setup(x => x.AccessAsync(accountId, userId, Token)).ReturnsAsync((AccountAccess?)null);
        var nonMemberResult = await controller.PlanningAccess(accountId, Token);
        nonMemberResult.Should().BeOfType<OkObjectResult>();

        // Member with billing owner & entitlements
        _ = permissions.Setup(x => x.AccessAsync(accountId, userId, Token))
            .ReturnsAsync(new AccountAccess(accountId, userId, "Owner", billingOwnerId));
        _ = permissions.Setup(x => x.HasAsync(accountId, userId, AccountPermissions.Budgets.View, Token)).ReturnsAsync(true);
        _ = permissions.Setup(x => x.HasAsync(accountId, userId, AccountPermissions.Budgets.Edit, Token)).ReturnsAsync(true);

        var validator = new Mock<IAccountValidator>();
        _ = validator.Setup(v => v.ValidateCreationAsync(It.IsAny<Account>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var (_, currency) = Currency.New("Real", "BRL", "R$");
        var (_, account) = await Account.NewAsync(AccountId.Load(accountId), "Main", "Desc", currency!, billingOwnerId, validator.Object, Token);
        _ = accounts.Setup(x => x.GetPartialAsync(AccountId.Load(accountId), AccountParts.Currency, Token)).ReturnsAsync(account);

        var snapshot = new EffectiveEntitlements(
            billingOwnerId, "free", "Free",
            new Dictionary<string, EntitlementValue>
            {
                [EntitlementCatalog.Limits.AssetsMax] = new LimitValue(5),
                [EntitlementCatalog.Limits.GoalsMax] = new LimitValue(3),
                [EntitlementCatalog.Limits.TasksMax] = new LimitValue(null),
            });
        _ = entitlements.Setup(x => x.GetForBillingOwnerAsync(billingOwnerId, Token)).ReturnsAsync(snapshot);

        var memberResult = await controller.PlanningAccess(accountId, Token);
        memberResult.Should().BeOfType<OkObjectResult>();

        // Is someone a member?
        var stranger = Guid.NewGuid();
        _ = permissions.Setup(x => x.AccessAsync(accountId, stranger, Token)).ReturnsAsync((AccountAccess?)null);
        MemberOf(await controller.IsMember(accountId, userId, Token)).Should().BeTrue();
        MemberOf(await controller.IsMember(accountId, stranger, Token)).Should().BeFalse();

        // AssetMovements
        _ = planning.Setup(x => x.GetAssetMovementSummariesAsync(AccountId.Load(accountId), It.IsAny<AssetMovementsQueryInput>(), Token))
            .ReturnsAsync(ApplicationResult<List<AssetMovementsSummaryOutput>?>.Success(Data: []));
        (await controller.AssetMovements(accountId, new AssetMovementsQueryInput(2026, []), Token)).Should().BeOfType<OkObjectResult>();

        // GoalMovements
        _ = planning.Setup(x => x.GetGoalMovementsSummaryAsync(AccountId.Load(accountId), goalId, Token))
            .ReturnsAsync(ApplicationResult<GoalMovementsSummaryOutput?>.Success(Data: new GoalMovementsSummaryOutput(goalId, 0m, [])));
        (await controller.GoalMovements(accountId, goalId, Token)).Should().BeOfType<OkObjectResult>();

        // CreateExpectedMovement
        _ = planning.Setup(x => x.CreateExpectedMovementFromTaskAsync(AccountId.Load(accountId), It.IsAny<CreateExpectedMovementFromTaskInput>(), user, Token))
            .ReturnsAsync(ApplicationResult<CreateExpectedMovementFromTaskOutput?>.Success(Data: new CreateExpectedMovementFromTaskOutput(Guid.NewGuid())));
        (await controller.CreateExpectedMovement(accountId,
            new CreateExpectedMovementFromTaskInput("T", DateTime.UtcNow, 50m, Guid.NewGuid(), null, null, null), Token))
            .Should().BeOfType<OkObjectResult>();

        // AssetLinkedMovements, Link, Unlink, Search
        var assetId = Guid.NewGuid();
        _ = planning.Setup(x => x.GetAssetLinkedMovementsAsync(AccountId.Load(accountId), assetId, Token))
            .ReturnsAsync(ApplicationResult<AssetLinkedMovementsOutput?>.Success(Data: new AssetLinkedMovementsOutput(assetId, [])));
        (await controller.AssetLinkedMovements(accountId, assetId, Token)).Should().BeOfType<OkObjectResult>();

        _ = planning.Setup(x => x.LinkMovementsToAssetAsync(AccountId.Load(accountId), assetId, It.IsAny<LinkAssetMovementsInput>(), Token))
            .ReturnsAsync(ApplicationResult<AssetLinkBatchOutput?>.Success(Data: new AssetLinkBatchOutput(1)));
        (await controller.LinkAssetMovements(accountId, assetId, new LinkAssetMovementsInput([Guid.NewGuid()], 2), Token))
            .Should().BeOfType<OkObjectResult>();

        _ = planning.Setup(x => x.UnlinkMovementsFromAssetAsync(AccountId.Load(accountId), assetId, It.IsAny<UnlinkAssetMovementsInput>(), Token))
            .ReturnsAsync(ApplicationResult<AssetLinkBatchOutput?>.Success(Data: new AssetLinkBatchOutput(1)));
        (await controller.UnlinkAssetMovements(accountId, assetId, new UnlinkAssetMovementsInput([Guid.NewGuid()]), Token))
            .Should().BeOfType<OkObjectResult>();

        _ = planning.Setup(x => x.SearchMovementsForPlanningAsync(AccountId.Load(accountId), "q", 2026, 3, true, Token))
            .ReturnsAsync(ApplicationResult<List<Andor.Accounts.Contracts.FinancialMovements.Response.FinancialMovementOutput>?>.Success(Data: []));
        (await controller.SearchMovements(accountId, "q", 2026, 3, true, Token)).Should().BeOfType<OkObjectResult>();
    }
}
