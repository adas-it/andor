using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Planning;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.Planning;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.AnnualBudgets.Repositories;
using Andor.Accounts.Domain.CategoryLinks;
using Andor.Accounts.Domain.CategoryLinks.Repositories;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.TestsUtil;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;

namespace Andor.Accounts.Infrastructure.Tests;

public class PlanningTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private AccountsContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AccountsContext>()
            .UseInMemoryDatabase(_databaseName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AccountsContext(options);
    }

    private async Task<(Account Account, SubCategoryId SubCategoryId, Guid PaymentMethodId, Guid Owner)> SeedAccountAsync()
    {
        var validator = new Mock<IAccountValidator>();
        _ = validator.Setup(v => v.ValidateCreationAsync(It.IsAny<Account>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var (_, currency) = Currency.New(GeneralFixture.GetValidName(), "USD", "$");
        var owner = Guid.NewGuid();
        var (_, account) = await Account.NewAsync(
            AccountId.New(), GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(),
            currency!, owner, validator.Object, Token);

        _ = account!.CreateCustomCategory(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), MovementType.MoneySpending, owner);
        _ = account.CreateCustomPaymentMethod(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), PaymentMethodKind.Cash, null, null, owner);
        var category = account.Categories.Single().Category;
        _ = account.CreateCustomSubCategory(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), category, null, owner);

        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, Token);
        return (account, account.SubCategories.Single().SubCategoryId, account.PaymentMethods.Single().PaymentMethodId.Value, owner);
    }

    [Fact]
    public async Task CategoryLinkRepository_ReplaceQueryAndRemove_WorkAsExpected()
    {
        var (account, subId, _, _) = await SeedAccountAsync();
        var assetId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var validSubs = new HashSet<SubCategoryId> { subId };
        var planned = new Dictionary<SubCategoryId, decimal> { [subId] = 1000m };

        var (res, links) = CategoryLink.BuildSet(account.Id,
        [
            new CategoryLinkValues(null, subId, assetId, null, 400m),
            new CategoryLinkValues(null, subId, null, goalId, 600m),
        ], validSubs, planned);
        res.IsSuccess.Should().BeTrue();

        var repo = new CategoryLinkRepository(CreateContext());
        await repo.ReplaceAsync(account.Id, links, Token);

        var byAccount = await new CategoryLinkRepository(CreateContext()).GetByAccountAsync(account.Id, Token);
        byAccount.Should().HaveCount(2);

        var bySub = await new CategoryLinkRepository(CreateContext()).GetBySubCategoryAsync(account.Id, subId, Token);
        bySub.Should().HaveCount(2);

        await new CategoryLinkRepository(CreateContext()).RemoveByAssetIdAsync(account.Id, assetId, Token);
        (await new CategoryLinkRepository(CreateContext()).GetByAccountAsync(account.Id, Token)).Should().HaveCount(1);

        // Removing non-existent assetId is a safe no-op
        await new CategoryLinkRepository(CreateContext()).RemoveByAssetIdAsync(account.Id, Guid.NewGuid(), Token);

        await new CategoryLinkRepository(CreateContext()).RemoveByGoalIdAsync(account.Id, goalId, Token);
        (await new CategoryLinkRepository(CreateContext()).GetByAccountAsync(account.Id, Token)).Should().BeEmpty();

        // Removing non-existent goalId is a safe no-op
        await new CategoryLinkRepository(CreateContext()).RemoveByGoalIdAsync(account.Id, Guid.NewGuid(), Token);
    }

    [Fact]
    public void CategoryLink_BuildSet_ExceedingMaxLinks_ReturnsFailure()
    {
        var subId = SubCategoryId.New();
        var items = Enumerable.Range(0, 501)
            .Select(_ => new CategoryLinkValues(null, subId, Guid.NewGuid(), null, 1m))
            .ToList();

        var (result, built) = CategoryLink.BuildSet(AccountId.New(), items, new HashSet<SubCategoryId> { subId }, new Dictionary<SubCategoryId, decimal>());
        result.IsFailure.Should().BeTrue();
        built.Should().BeEmpty();
    }

    [Fact]
    public async Task PlanningQueriesRepository_SummariesGoalMovementsAndClear_WorkAsExpected()
    {
        var (account, subId, pmId, owner) = await SeedAccountAsync();
        var assetId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var sub = account.SubCategories.Single().SubCategory!;
        var pm = account.PaymentMethods.Single().PaymentMethod!;

        var (_, m1) = FinancialMovement.Create(FinancialMovementId.New(),
            new MovementDetails(new DateTime(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc), "A1", null, 150m, pm, MovementStatus.Accomplished, SubCategory: sub, AssetId: assetId),
            account, owner, new DateTime(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc));

        var (_, m2) = FinancialMovement.Create(FinancialMovementId.New(),
            new MovementDetails(new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc), "A2", null, 50m, pm, MovementStatus.Accomplished, SubCategory: sub, AssetId: assetId),
            account, owner, new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc));

        var (_, m3) = FinancialMovement.Create(FinancialMovementId.New(),
            new MovementDetails(new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc), "G1", null, 200m, pm, MovementStatus.Accomplished, SubCategory: sub, GoalId: goalId),
            account, owner, new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc));

        var (_, mAcq) = FinancialMovement.Create(FinancialMovementId.New(),
            new MovementDetails(new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc), "Car Purchase", "Peugeot 308", 8890m, pm, MovementStatus.Accomplished, SubCategory: sub, AssetId: assetId, AssetRole: AssetMovementRole.Acquisition),
            account, owner, new DateTime(2026, 2, 10, 0, 0, 0, DateTimeKind.Utc));

        var (_, mLoan) = FinancialMovement.Create(FinancialMovementId.New(),
            new MovementDetails(new DateTime(2026, 2, 11, 0, 0, 0, DateTimeKind.Utc), "Loan Disb", null, 10000m, pm, MovementStatus.Accomplished, SubCategory: sub, AssetId: assetId, AssetRole: AssetMovementRole.LoanDisbursement),
            account, owner, new DateTime(2026, 2, 11, 0, 0, 0, DateTimeKind.Utc));

        var (_, mDebt) = FinancialMovement.Create(FinancialMovementId.New(),
            new MovementDetails(new DateTime(2026, 3, 15, 0, 0, 0, DateTimeKind.Utc), "Installment 1", null, 178.52m, pm, MovementStatus.Accomplished, SubCategory: sub, AssetId: assetId, AssetRole: AssetMovementRole.DebtPayment),
            account, owner, new DateTime(2026, 3, 15, 0, 0, 0, DateTimeKind.Utc));

        var (_, mExp) = FinancialMovement.Create(FinancialMovementId.New(),
            new MovementDetails(new DateTime(2026, 3, 20, 0, 0, 0, DateTimeKind.Utc), "Insurance", null, 350m, pm, MovementStatus.Accomplished, SubCategory: sub, AssetId: assetId, AssetRole: AssetMovementRole.Expense),
            account, owner, new DateTime(2026, 3, 20, 0, 0, 0, DateTimeKind.Utc));

        _ = account.AddFinancialMovement(m1!, owner);
        _ = account.AddFinancialMovement(m2!, owner);
        _ = account.AddFinancialMovement(m3!, owner);
        _ = account.AddFinancialMovement(mAcq!, owner);
        _ = account.AddFinancialMovement(mLoan!, owner);
        _ = account.AddFinancialMovement(mDebt!, owner);
        _ = account.AddFinancialMovement(mExp!, owner);

        var cmdRepo = new CommandsAccountRepository(CreateContext());
        await cmdRepo.UpsertFinancialMovement(m1!, Token);
        await cmdRepo.UpsertFinancialMovement(m2!, Token);
        await cmdRepo.UpsertFinancialMovement(m3!, Token);
        await cmdRepo.UpsertFinancialMovement(mAcq!, Token);
        await cmdRepo.UpsertFinancialMovement(mLoan!, Token);
        await cmdRepo.UpsertFinancialMovement(mDebt!, Token);
        await cmdRepo.UpsertFinancialMovement(mExp!, Token);
        await cmdRepo.PersistAsync(account, Token);

        var repo = new PlanningQueriesRepository(CreateContext());

        (await repo.GetAssetMovementSummariesAsync(account.Id, 2026, [], Token)).Should().BeEmpty();

        var missingAssetId = Guid.NewGuid();
        var summaries = await repo.GetAssetMovementSummariesAsync(account.Id, 2026,
        [
            new AssetMovementQueryItem(assetId, new DateOnly(2026, 2, 1)),
            new AssetMovementQueryItem(missingAssetId, new DateOnly(2026, 2, 1)),
        ], Token);
        summaries.Should().HaveCount(2);
        summaries[0].SumSinceValueDate.Should().Be(150m);
        summaries[0].YearTotal.Should().Be(200m);
        summaries[0].DebtPaymentsSinceValueDate.Should().Be(178.52m);
        summaries[0].YearExpenses.Should().Be(528.52m);
        summaries[0].AcquisitionTotal.Should().Be(8890m);
        summaries[0].LoanDisbursementTotal.Should().Be(10000m);
        summaries[0].MovementCount.Should().Be(6);

        // Linked movements list, search, bulk link and bulk unlink
        var linked = await repo.GetAssetMovementsAsync(account.Id, assetId, Token);
        linked.Should().HaveCount(6);

        var searchAll = await repo.SearchMovementsForPlanningAsync(
            account.Id, "Peugeot", 2026, 2, unlinkedOnly: false, Token);
        searchAll.Should().ContainSingle(x => x.Id == mAcq!.Id);

        var searchUnlinked = await repo.SearchMovementsForPlanningAsync(
            account.Id, null, null, null, unlinkedOnly: true, Token);
        searchUnlinked.Should().ContainSingle(x => x.Id == m3!.Id);

        (await new PlanningQueriesRepository(CreateContext()).LinkMovementsToAssetAsync(account.Id, assetId, [], AssetMovementRole.Expense, Token)).Should().Be(0);
        (await new PlanningQueriesRepository(CreateContext()).LinkMovementsToAssetAsync(account.Id, assetId, [m3!.Id.Value], AssetMovementRole.Expense, Token)).Should().Be(1);
        (await new PlanningQueriesRepository(CreateContext()).UnlinkMovementsFromAssetAsync(account.Id, assetId, [], Token)).Should().Be(0);
        (await new PlanningQueriesRepository(CreateContext()).UnlinkMovementsFromAssetAsync(account.Id, assetId, [m3.Id.Value], Token)).Should().Be(1);
        summaries[1].MovementCount.Should().Be(0);

        var goalMovements = await repo.GetGoalMovementsAsync(account.Id, goalId, Token);
        goalMovements.Should().ContainSingle(x => x.GoalId == goalId);

        var firstPm = await repo.GetFirstActivePaymentMethodIdAsync(account.Id, Token);
        firstPm.Should().Be(pmId);

        await new PlanningQueriesRepository(CreateContext()).ClearAssetReferencesAsync(account.Id, assetId, Token);
        var afterClearAsset = await new PlanningQueriesRepository(CreateContext()).GetAssetMovementSummariesAsync(
            account.Id, 2026, [new AssetMovementQueryItem(assetId, new DateOnly(2026, 1, 1))], Token);
        afterClearAsset.Single().MovementCount.Should().Be(0);

        await new PlanningQueriesRepository(CreateContext()).ClearGoalReferencesAsync(account.Id, goalId, Token);
        (await new PlanningQueriesRepository(CreateContext()).GetGoalMovementsAsync(account.Id, goalId, Token)).Should().BeEmpty();
    }

    [Fact]
    public async Task CategoryLinksService_GetAndSave_CoverHappyAndErrorPaths()
    {
        var (account, subId, _, _) = await SeedAccountAsync();
        var accountsMock = new Mock<IAccountQueriesRepository>();
        var budgetsMock = new Mock<ICommandsAnnualBudgetRepository>();
        var linksRepo = new CategoryLinkRepository(CreateContext());

        var service = new CategoryLinksService(accountsMock.Object, budgetsMock.Object, linksRepo);

        // Account not found
        _ = accountsMock.Setup(x => x.GetPartialAsync(account.Id, It.IsAny<AccountParts>(), Token))
            .ReturnsAsync((Account?)null);
        (await service.GetAsync(account.Id, 2026, 3, Token)).IsFailure.Should().BeTrue();
        (await service.SaveAsync(account.Id, 2026, 3, new SaveCategoryLinksInput([]), Token)).IsFailure.Should().BeTrue();

        // Account found + annual budget line
        _ = accountsMock.Setup(x => x.GetPartialAsync(account.Id, It.IsAny<AccountParts>(), Token))
            .ReturnsAsync(account);
        var (_, budget) = AnnualBudget.New(account.Id, 2026, 2025, 2026);
        var amounts = Enumerable.Repeat(500m, 12).ToArray();
        _ = budget!.Replace(0, [new AnnualBudgetLineValues(subId, amounts)], new HashSet<SubCategoryId> { subId }, Guid.NewGuid());
        _ = budgetsMock.Setup(x => x.GetAsync(account.Id, 2026, Token)).ReturnsAsync(budget);

        var assetId = Guid.NewGuid();
        var saveResult = await service.SaveAsync(account.Id, 2026, 3,
            new SaveCategoryLinksInput([new CategoryLinkInput(null, subId.Value, assetId, null, 250m)]), Token);
        saveResult.IsSuccess.Should().BeTrue();
        saveResult.Data!.Links.Should().ContainSingle(l => l.AssetId == assetId && l.PlannedMonthlyAmount == 250m);

        var getResult = await service.GetAsync(account.Id, 2026, 3, Token);
        getResult.IsSuccess.Should().BeTrue();
        getResult.Data!.Links.Should().ContainSingle();

        // B-08: distribution mismatch across multiple assets (300 + 300 != 500) saves with warning 3921
        var overResult = await service.SaveAsync(account.Id, 2026, 3,
            new SaveCategoryLinksInput([
                new CategoryLinkInput(null, subId.Value, assetId, null, 300m),
                new CategoryLinkInput(null, subId.Value, Guid.NewGuid(), null, 300m),
            ]), Token);
        overResult.IsSuccess.Should().BeTrue();
        overResult.Warnings.Should().Contain(w => w.Code == 3921);
    }

    [Fact]
    public async Task PlanningSupportService_AllOperations_CoverHappyAndErrorPaths()
    {
        var (account, subId, pmId, owner) = await SeedAccountAsync();
        var queriesMock = new Mock<IPlanningQueriesRepository>();
        var linksMock = new Mock<ICategoryLinkRepository>();
        var accountsMock = new Mock<IAccountQueriesRepository>();
        var outputBuilderMock = new Mock<IMovementOutputBuilder>();
        var movementCommandsMock = new Mock<IFinancialMovementCommandsService>();

        var service = new PlanningSupportService(
            queriesMock.Object, linksMock.Object, accountsMock.Object,
            outputBuilderMock.Object, movementCommandsMock.Object);

        var assetId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var user = new ApplicationUser(owner, "Users", true, "TenantA");

        // Asset summaries
        _ = queriesMock.Setup(x => x.GetAssetMovementSummariesAsync(account.Id, 2026, It.IsAny<IReadOnlyList<AssetMovementQueryItem>>(), Token))
            .ReturnsAsync([new AssetMovementsSummaryOutput(assetId, 10m, 20m, 1)]);
        var assetRes = await service.GetAssetMovementSummariesAsync(account.Id,
            new AssetMovementsQueryInput(2026, [new AssetMovementQueryItem(assetId, new DateOnly(2026, 1, 1))]), Token);
        assetRes.IsSuccess.Should().BeTrue();
        assetRes.Data.Should().ContainSingle();

        // Goal summary: account not found
        _ = accountsMock.Setup(x => x.GetPartialAsync(account.Id, AccountParts.Classification, Token))
            .ReturnsAsync((Account?)null);
        (await service.GetGoalMovementsSummaryAsync(account.Id, goalId, Token)).IsFailure.Should().BeTrue();

        // Goal summary: found
        _ = accountsMock.Setup(x => x.GetPartialAsync(account.Id, AccountParts.Classification, Token))
            .ReturnsAsync(account);
        var sub = account.SubCategories.Single().SubCategory!;
        var pm = account.PaymentMethods.Single().PaymentMethod!;
        var (_, mov) = FinancialMovement.Create(FinancialMovementId.New(),
            new MovementDetails(new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc), "Deposit", null, 123.45m, pm, MovementStatus.Accomplished, SubCategory: sub),
            account, owner, new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc));
        _ = queriesMock.Setup(x => x.GetGoalMovementsAsync(account.Id, goalId, Token)).ReturnsAsync([mov!]);
        _ = outputBuilderMock.Setup(x => x.BuildAsync(account, It.IsAny<IReadOnlyList<FinancialMovement>>(), null, Token))
            .ReturnsAsync([]);
        var goalRes = await service.GetGoalMovementsSummaryAsync(account.Id, goalId, Token);
        goalRes.IsSuccess.Should().BeTrue();
        goalRes.Data!.TotalAmount.Should().Be(123.45m);

        // Linked movements + search + bulk link/unlink
        _ = queriesMock.Setup(x => x.GetAssetMovementsAsync(account.Id, assetId, Token)).ReturnsAsync([mov!]);
        var linkedRes = await service.GetAssetLinkedMovementsAsync(account.Id, assetId, Token);
        linkedRes.IsSuccess.Should().BeTrue();
        linkedRes.Data!.AssetId.Should().Be(assetId);

        _ = queriesMock.Setup(x => x.SearchMovementsForPlanningAsync(account.Id, "Dep", 2026, 4, false, Token)).ReturnsAsync([mov!]);
        var searchRes = await service.SearchMovementsForPlanningAsync(account.Id, "Dep", 2026, 4, false, Token);
        searchRes.IsSuccess.Should().BeTrue();

        _ = queriesMock.Setup(x => x.LinkMovementsToAssetAsync(account.Id, assetId, It.IsAny<IReadOnlyList<Guid>>(), AssetMovementRole.Acquisition, Token))
            .ReturnsAsync(1);
        var linkRes = await service.LinkMovementsToAssetAsync(account.Id, assetId, new LinkAssetMovementsInput([mov!.Id.Value], (int)AssetMovementRole.Acquisition), Token);
        linkRes.IsSuccess.Should().BeTrue();
        linkRes.Data!.UpdatedCount.Should().Be(1);

        var emptyAssetRes = await service.LinkMovementsToAssetAsync(account.Id, Guid.Empty, new LinkAssetMovementsInput([mov.Id.Value], (int)AssetMovementRole.Acquisition), Token);
        emptyAssetRes.IsFailure.Should().BeTrue();

        var badRoleRes = await service.LinkMovementsToAssetAsync(account.Id, assetId, new LinkAssetMovementsInput([mov.Id.Value], 999), Token);
        badRoleRes.IsFailure.Should().BeTrue();

        _ = queriesMock.Setup(x => x.UnlinkMovementsFromAssetAsync(account.Id, assetId, It.IsAny<IReadOnlyList<Guid>>(), Token))
            .ReturnsAsync(1);
        var unlinkRes = await service.UnlinkMovementsFromAssetAsync(account.Id, assetId, new UnlinkAssetMovementsInput([mov.Id.Value]), Token);
        unlinkRes.IsSuccess.Should().BeTrue();
        unlinkRes.Data!.UpdatedCount.Should().Be(1);

        // Account not found paths for linked movements & search
        _ = accountsMock.Setup(x => x.GetPartialAsync(account.Id, AccountParts.Classification, Token)).ReturnsAsync((Account?)null);
        (await service.GetAssetLinkedMovementsAsync(account.Id, assetId, Token)).IsFailure.Should().BeTrue();
        (await service.SearchMovementsForPlanningAsync(account.Id, null, null, null, false, Token)).IsFailure.Should().BeTrue();

        // CreateExpectedMovementFromTask: no active PM
        _ = queriesMock.Setup(x => x.GetFirstActivePaymentMethodIdAsync(account.Id, Token)).ReturnsAsync((Guid?)null);
        var noPmRes = await service.CreateExpectedMovementFromTaskAsync(account.Id,
            new CreateExpectedMovementFromTaskInput("Task 1", new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc), 100m, subId.Value, null, assetId, null),
            user, Token);
        noPmRes.IsFailure.Should().BeTrue();

        // CreateExpectedMovementFromTask: command failure
        _ = queriesMock.Setup(x => x.GetFirstActivePaymentMethodIdAsync(account.Id, Token)).ReturnsAsync(pmId);
        _ = movementCommandsMock.Setup(x => x.AddAsync(It.IsAny<AddFinancialMovementCommand>()))
            .ReturnsAsync(ApplicationResult<FinancialMovementOutput?>.Failure([new ErrorModel(1, "err", "x")]));
        var failCmdRes = await service.CreateExpectedMovementFromTaskAsync(account.Id,
            new CreateExpectedMovementFromTaskInput("Task 1", new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc), 100m, subId.Value, null, assetId, null),
            user, Token);
        failCmdRes.IsFailure.Should().BeTrue();

        // CreateExpectedMovementFromTask: success
        var createdId = Guid.NewGuid();
        var createdOutput = new FinancialMovementOutput
        {
            Id = createdId,
            Name = "Task 1",
            Value = 100m,
        };
        _ = movementCommandsMock.Setup(x => x.AddAsync(It.IsAny<AddFinancialMovementCommand>()))
            .ReturnsAsync(ApplicationResult<FinancialMovementOutput?>.Success(Data: createdOutput));
        var okCmdRes = await service.CreateExpectedMovementFromTaskAsync(account.Id,
            new CreateExpectedMovementFromTaskInput("Task 1", new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc), 100m, subId.Value, pmId, assetId, goalId),
            user, Token);
        okCmdRes.IsSuccess.Should().BeTrue();
        okCmdRes.Data!.MovementId.Should().Be(createdId);

        // Clear links
        await service.ClearAssetLinksAsync(account.Id, assetId, Token);
        linksMock.Verify(x => x.RemoveByAssetIdAsync(account.Id, assetId, Token), Times.Once);
        queriesMock.Verify(x => x.ClearAssetReferencesAsync(account.Id, assetId, Token), Times.Once);

        await service.ClearGoalLinksAsync(account.Id, goalId, Token);
        linksMock.Verify(x => x.RemoveByGoalIdAsync(account.Id, goalId, Token), Times.Once);
        queriesMock.Verify(x => x.ClearGoalReferencesAsync(account.Id, goalId, Token), Times.Once);
    }
}
