using System.Net;
using System.Text;
using System.Text.Json;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Application.Planning;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.Planning;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CategoryLinks.Repositories;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PaymentMethods.ValueObjects;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Accounts.Infrastructure;
using Andor.Accounts.Infrastructure.Context;
using Andor.Accounts.RestApi;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Andor.Accounts.ComponentTests;

public sealed class PlanningSupportCoverageTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<(Account Account, Domain.SubCategories.SubCategory SubCategory, PaymentMethod PaymentMethod)> CreateSeededAccountAsync(AccountId accountId, Guid ownerId)
    {
        var validator = new Mock<IAccountValidator>();
        _ = validator.Setup(v => v.ValidateCreationAsync(It.IsAny<Account>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var (_, currency) = Currency.New("Euro", "EUR", "€");
        var (_, account) = await Account.NewAsync(accountId, "Main", "Desc", currency!, ownerId, validator.Object, Token);
        _ = account!.CreateCustomCategory("General", "Desc", MovementType.MoneySpending, ownerId);
        _ = account.CreateCustomPaymentMethod("Cash", "Desc", PaymentMethodKind.Cash, null, null, ownerId);
        var category = account.Categories.Single().Category;
        _ = account.CreateCustomSubCategory("Default", "Desc", category, null, ownerId);
        return (account, account.SubCategories.Single().SubCategory!, account.PaymentMethods.Single().PaymentMethod!);
    }

    private static FinancialMovement CreateMovement(
        Account account,
        PaymentMethod pm,
        Domain.SubCategories.SubCategory? subCat,
        Guid ownerId,
        decimal value = 100m,
        MovementStatus? status = null,
        TransferKind? transferKind = null,
        Guid? assetId = null,
        AssetMovementRole? assetRole = null,
        Guid? goalId = null,
        Guid? planningTaskId = null,
        string? originDetail = null)
    {
        var details = new MovementDetails(
            DateTime.UtcNow.Date,
            "Sample",
            null,
            value,
            pm,
            status ?? MovementStatus.Expected,
            SubCategory: subCat,
            AssetId: assetId,
            AssetRole: assetRole,
            GoalId: goalId,
            PlanningTaskId: planningTaskId,
            Type: transferKind.HasValue ? MovementType.Transfer : null,
            TransferKind: transferKind);
        var (_, movement) = FinancialMovement.Create(
            FinancialMovementId.New(),
            details,
            account,
            ownerId,
            DateTime.UtcNow,
            MovementOrigin.Manual,
            originDetail);
        return movement!;
    }

    [Fact]
    public async Task PlanningSupportService_TaskMovementsAndLinks_CoverAllBranches()
    {
        var accountId = AccountId.New();
        var userId = Guid.NewGuid();
        var user = new ApplicationUser(userId, "Users", true, "TenantA");
        var assetId = Guid.NewGuid();
        var goalId = Guid.NewGuid();
        var taskId = Guid.NewGuid();

        var queries = new Mock<IPlanningQueriesRepository>();
        var links = new Mock<ICategoryLinkRepository>();
        var accounts = new Mock<IAccountQueriesRepository>();
        var builder = new Mock<IMovementOutputBuilder>();
        var commands = new Mock<IFinancialMovementCommandsService>();

        var (account, subCat, pm) = await CreateSeededAccountAsync(accountId, userId);
        var pmId = pm.Id.Value;
        var subCatId = subCat.Id.Value;
        _ = accounts.Setup(x => x.GetPartialAsync(accountId, AccountParts.Classification, Token)).ReturnsAsync(account);
        _ = builder.Setup(x => x.BuildAsync(account, It.IsAny<List<FinancialMovement>>(), null, Token)).ReturnsAsync([]);

        var service = new PlanningSupportService(queries.Object, links.Object, accounts.Object, builder.Object, commands.Object);

        // Summaries, linked movements, search, goal summary
        _ = queries.Setup(x => x.GetAssetMovementSummariesAsync(accountId, 2026, It.IsAny<IReadOnlyList<AssetMovementQueryItem>>(), Token))
            .ReturnsAsync([]);
        (await service.GetAssetMovementSummariesAsync(accountId, new AssetMovementsQueryInput(2026, null!), Token)).IsSuccess.Should().BeTrue();

        _ = queries.Setup(x => x.GetAssetMovementsAsync(accountId, assetId, Token)).ReturnsAsync([]);
        (await service.GetAssetLinkedMovementsAsync(accountId, assetId, Token)).IsSuccess.Should().BeTrue();

        _ = queries.Setup(x => x.SearchMovementsForPlanningAsync(accountId, "q", 2026, 3, true, Token)).ReturnsAsync([]);
        (await service.SearchMovementsForPlanningAsync(accountId, "q", 2026, 3, true, Token)).IsSuccess.Should().BeTrue();

        var goalMove = CreateMovement(account, pm, subCat, userId, 250m, MovementStatus.Accomplished, goalId: goalId);
        _ = queries.Setup(x => x.GetGoalMovementsAsync(accountId, goalId, Token)).ReturnsAsync([goalMove]);
        var goalSummary = await service.GetGoalMovementsSummaryAsync(accountId, goalId, Token);
        goalSummary.IsSuccess.Should().BeTrue();
        goalSummary.Data!.TotalAmount.Should().Be(250m);

        // Link / Unlink validation & happy path
        (await service.LinkMovementsToAssetAsync(accountId, Guid.Empty, new LinkAssetMovementsInput([], 1), Token)).IsFailure.Should().BeTrue();
        (await service.LinkMovementsToAssetAsync(accountId, assetId, new LinkAssetMovementsInput([], 999), Token)).IsFailure.Should().BeTrue();
        _ = queries.Setup(x => x.LinkMovementsToAssetAsync(accountId, assetId, It.IsAny<IReadOnlyList<Guid>>(), AssetMovementRole.Expense, Token)).ReturnsAsync(1);
        (await service.LinkMovementsToAssetAsync(accountId, assetId, new LinkAssetMovementsInput([Guid.NewGuid()], (int)AssetMovementRole.Expense), Token)).Data!.UpdatedCount.Should().Be(1);

        _ = queries.Setup(x => x.UnlinkMovementsFromAssetAsync(accountId, assetId, It.IsAny<IReadOnlyList<Guid>>(), Token)).ReturnsAsync(1);
        (await service.UnlinkMovementsFromAssetAsync(accountId, assetId, new UnlinkAssetMovementsInput([Guid.NewGuid()]), Token)).Data!.UpdatedCount.Should().Be(1);

        // Account not found branches
        var missingAccountId = AccountId.New();
        (await service.GetAssetLinkedMovementsAsync(missingAccountId, assetId, Token)).IsFailure.Should().BeTrue();
        (await service.SearchMovementsForPlanningAsync(missingAccountId, null, null, null, false, Token)).IsFailure.Should().BeTrue();
        (await service.GetGoalMovementsSummaryAsync(missingAccountId, goalId, Token)).IsFailure.Should().BeTrue();

        // CreateExpectedMovementFromTaskAsync: no PM -> failure, with PM -> success
        (await service.CreateExpectedMovementFromTaskAsync(accountId,
            new CreateExpectedMovementFromTaskInput("Bill", DateTime.UtcNow, 50m, subCatId, null, assetId, goalId), user, Token)).IsFailure.Should().BeTrue();

        var createdMoveId = Guid.NewGuid();
        _ = queries.Setup(x => x.GetFirstActivePaymentMethodIdAsync(accountId, Token)).ReturnsAsync(pmId);
        _ = commands.Setup(x => x.AddAsync(It.IsAny<AddFinancialMovementCommand>()))
            .ReturnsAsync(ApplicationResult<FinancialMovementOutput?>.Success(Data: new FinancialMovementOutput { Id = createdMoveId }));
        var createdExpected = await service.CreateExpectedMovementFromTaskAsync(accountId,
            new CreateExpectedMovementFromTaskInput("Bill", DateTime.UtcNow, 50m, subCatId, null, assetId, goalId, (int)AssetMovementRole.Expense, taskId, false), user, Token);
        createdExpected.IsSuccess.Should().BeTrue();

        // Update, Realize, Revert, Delete expected movement
        var taskMove = CreateMovement(account, pm, subCat, userId, 50m, MovementStatus.Expected, assetId: assetId, assetRole: AssetMovementRole.Expense, planningTaskId: taskId, originDetail: "Task");
        _ = queries.Setup(x => x.GetMovementForPlanningAsync(accountId, taskMove.Id.Value, Token)).ReturnsAsync(taskMove);
        _ = commands.Setup(x => x.EditAsync(It.IsAny<EditFinancialMovementCommand>()))
            .ReturnsAsync(ApplicationResult<FinancialMovementOutput?>.Success(Data: null));
        _ = commands.Setup(x => x.DeleteAsync(It.IsAny<DeleteFinancialMovementCommand>()))
            .ReturnsAsync(ApplicationResult<FinancialMovementOutput?>.Success(Data: null));

        (await service.UpdateExpectedMovementFromTaskAsync(accountId, Guid.NewGuid(),
            new UpdateExpectedMovementFromTaskInput("B", DateTime.UtcNow, 60m, subCatId), user, Token)).IsFailure.Should().BeTrue();
        (await service.UpdateExpectedMovementFromTaskAsync(accountId, taskMove.Id.Value,
            new UpdateExpectedMovementFromTaskInput("B", DateTime.UtcNow, 60m, subCatId, pmId, assetId, (int)AssetMovementRole.Expense, goalId), user, Token)).IsSuccess.Should().BeTrue();

        // Realize: not found, non-task, existing accomplished link, normal task realize
        (await service.RealizeExpectedMovementAsync(accountId, Guid.NewGuid(), new RealizeExpectedMovementInput(50m, DateTime.UtcNow), user, Token)).IsFailure.Should().BeTrue();
        var plainMove = CreateMovement(account, pm, subCat, userId, 50m, MovementStatus.Expected);
        _ = queries.Setup(x => x.GetMovementForPlanningAsync(accountId, plainMove.Id.Value, Token)).ReturnsAsync(plainMove);
        (await service.RealizeExpectedMovementAsync(accountId, plainMove.Id.Value, new RealizeExpectedMovementInput(50m, DateTime.UtcNow), user, Token)).IsFailure.Should().BeTrue();

        var existingAccomplished = CreateMovement(account, pm, subCat, userId, 50m, MovementStatus.Accomplished);
        _ = queries.Setup(x => x.GetMovementForPlanningAsync(accountId, existingAccomplished.Id.Value, Token)).ReturnsAsync(existingAccomplished);
        (await service.RealizeExpectedMovementAsync(accountId, existingAccomplished.Id.Value,
            new RealizeExpectedMovementInput(50m, DateTime.UtcNow, userId, taskId, assetId, (int)AssetMovementRole.Expense, goalId), user, Token)).IsSuccess.Should().BeTrue();

        (await service.RealizeExpectedMovementAsync(accountId, taskMove.Id.Value,
            new RealizeExpectedMovementInput(55m, DateTime.UtcNow, userId, taskId, assetId, (int)AssetMovementRole.Expense, goalId), user, Token)).IsSuccess.Should().BeTrue();

        // Revert: not found, unlinkOnly, full revert
        (await service.RevertExpectedMovementAsync(accountId, Guid.NewGuid(), new RevertExpectedMovementInput(false), user, Token)).IsFailure.Should().BeTrue();
        (await service.RevertExpectedMovementAsync(accountId, taskMove.Id.Value, new RevertExpectedMovementInput(true), user, Token)).IsSuccess.Should().BeTrue();
        (await service.RevertExpectedMovementAsync(accountId, taskMove.Id.Value, new RevertExpectedMovementInput(false, 50m, DateTime.UtcNow), user, Token)).IsSuccess.Should().BeTrue();

        // Delete expected: not found, valid
        (await service.DeleteExpectedMovementAsync(accountId, Guid.NewGuid(), user, Token)).IsFailure.Should().BeTrue();
        (await service.DeleteExpectedMovementAsync(accountId, taskMove.Id.Value, user, Token)).IsSuccess.Should().BeTrue();

        // FindMatchingMovement
        (await service.FindMatchingMovementAsync(accountId, 50m, DateOnly.FromDateTime(DateTime.UtcNow), subCatId, Token)).Data.Should().BeNull();
        _ = queries.Setup(x => x.FindMatchingExpenseMovementAsync(accountId, 50m, It.IsAny<DateOnly>(), subCatId, Token)).ReturnsAsync(existingAccomplished);
        (await service.FindMatchingMovementAsync(accountId, 50m, DateOnly.FromDateTime(DateTime.UtcNow), subCatId, Token)).Data.Should().NotBeNull();

        // Clear links
        await service.ClearAssetLinksAsync(accountId, assetId, Token);
        await service.ClearGoalLinksAsync(accountId, goalId, Token);
    }

    [Fact]
    public async Task PlanningSupportService_InvestmentTransfers_CoverAllBranches()
    {
        var accountId = AccountId.New();
        var userId = Guid.NewGuid();
        var user = new ApplicationUser(userId, "Users", true, "TenantA");
        var brokerId = Guid.NewGuid();
        var newPmId = Guid.NewGuid();

        var (account, subCat, pm) = await CreateSeededAccountAsync(accountId, userId);
        var pmId = pm.Id.Value;

        var queries = new Mock<IPlanningQueriesRepository>();
        var links = new Mock<ICategoryLinkRepository>();
        var accounts = new Mock<IAccountQueriesRepository>();
        var builder = new Mock<IMovementOutputBuilder>();
        var commands = new Mock<IFinancialMovementCommandsService>();

        var service = new PlanningSupportService(queries.Object, links.Object, accounts.Object, builder.Object, commands.Object);

        // Validation failures
        (await service.CreateInvestmentTransferAsync(accountId, new PlanningTransferInput(brokerId, "bad", 100m, DateTime.UtcNow), user, Token)).IsFailure.Should().BeTrue();
        (await service.CreateInvestmentTransferAsync(accountId, new PlanningTransferInput(brokerId, "deposit", 0m, DateTime.UtcNow), user, Token)).IsFailure.Should().BeTrue();
        (await service.CreateInvestmentTransferAsync(accountId, new PlanningTransferInput(brokerId, "deposit", 100m, DateTime.UtcNow.AddDays(5)), user, Token)).IsFailure.Should().BeTrue();
        (await service.CreateInvestmentTransferAsync(accountId, new PlanningTransferInput(brokerId, "deposit", 100m, DateTime.UtcNow), user, Token)).IsFailure.Should().BeTrue();

        // Success deposit & withdrawal
        var createdId = Guid.NewGuid();
        _ = queries.Setup(x => x.GetFirstActiveNonCreditPaymentMethodIdAsync(accountId, Token)).ReturnsAsync(pmId);
        _ = queries.Setup(x => x.IsActiveNonCreditPaymentMethodAsync(accountId, newPmId, Token)).ReturnsAsync(true);
        _ = commands.Setup(x => x.AddAsync(It.IsAny<AddFinancialMovementCommand>()))
            .ReturnsAsync(ApplicationResult<FinancialMovementOutput?>.Success(Data: new FinancialMovementOutput { Id = createdId }));
        _ = commands.Setup(x => x.EditAsync(It.IsAny<EditFinancialMovementCommand>()))
            .ReturnsAsync(ApplicationResult<FinancialMovementOutput?>.Success(Data: null));
        _ = commands.Setup(x => x.DeleteAsync(It.IsAny<DeleteFinancialMovementCommand>()))
            .ReturnsAsync(ApplicationResult<FinancialMovementOutput?>.Success(Data: null));

        var dep = await service.CreateInvestmentTransferAsync(accountId, new PlanningTransferInput(brokerId, "deposit", 100m, DateTime.UtcNow), user, Token);
        dep.IsSuccess.Should().BeTrue();
        var wdr = await service.CreateInvestmentTransferAsync(accountId, new PlanningTransferInput(brokerId, "withdrawal", 50m, DateTime.UtcNow, newPmId, "Cash out", Guid.NewGuid()), user, Token);
        wdr.IsSuccess.Should().BeTrue();

        // Idempotent retry
        var transferMove = CreateMovement(account, pm, null, userId, 100m, MovementStatus.Accomplished, transferKind: TransferKind.InvestmentDeposit, assetId: brokerId, assetRole: AssetMovementRole.Contribution);
        _ = queries.Setup(x => x.GetMovementForPlanningAsync(accountId, transferMove.Id.Value, Token)).ReturnsAsync(transferMove);
        var retry = await service.CreateInvestmentTransferAsync(accountId, new PlanningTransferInput(brokerId, "deposit", 100m, DateTime.UtcNow, TransferId: transferMove.Id.Value), user, Token);
        retry.IsSuccess.Should().BeTrue();
        retry.Data!.MovementId.Should().Be(transferMove.Id.Value);

        // Update transfer validation & happy path
        (await service.UpdateInvestmentTransferAsync(accountId, Guid.NewGuid(), new PlanningTransferInput(brokerId, "deposit", 100m, DateTime.UtcNow), user, Token)).IsFailure.Should().BeTrue();
        (await service.UpdateInvestmentTransferAsync(accountId, transferMove.Id.Value, new PlanningTransferInput(brokerId, "deposit", -5m, DateTime.UtcNow), user, Token)).IsFailure.Should().BeTrue();
        (await service.UpdateInvestmentTransferAsync(accountId, transferMove.Id.Value, new PlanningTransferInput(brokerId, "deposit", 100m, DateTime.UtcNow.AddDays(5)), user, Token)).IsFailure.Should().BeTrue();
        (await service.UpdateInvestmentTransferAsync(accountId, transferMove.Id.Value, new PlanningTransferInput(brokerId, "deposit", 100m, DateTime.UtcNow, Guid.NewGuid()), user, Token)).IsFailure.Should().BeTrue();
        (await service.UpdateInvestmentTransferAsync(accountId, transferMove.Id.Value, new PlanningTransferInput(brokerId, "deposit", 120m, DateTime.UtcNow, newPmId, "Updated"), user, Token)).IsSuccess.Should().BeTrue();

        // Delete transfer: idempotent null, non-transfer failure, valid delete
        (await service.DeleteInvestmentTransferAsync(accountId, Guid.NewGuid(), user, Token)).IsSuccess.Should().BeTrue();
        var nonTransfer = CreateMovement(account, pm, subCat, userId, 20m, MovementStatus.Accomplished);
        _ = queries.Setup(x => x.GetMovementForPlanningAsync(accountId, nonTransfer.Id.Value, Token)).ReturnsAsync(nonTransfer);
        (await service.DeleteInvestmentTransferAsync(accountId, nonTransfer.Id.Value, user, Token)).IsFailure.Should().BeTrue();
        (await service.DeleteInvestmentTransferAsync(accountId, transferMove.Id.Value, user, Token)).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task PlanningQueriesRepository_ExecutesQueriesAgainstInMemoryContext()
    {
        var options = new DbContextOptionsBuilder<AccountsContext>()
            .UseInMemoryDatabase($"accounts-planning-{Guid.NewGuid():N}")
            .Options;
        await using var ctx = new AccountsContext(options);

        var accountId = AccountId.New();
        var userId = Guid.NewGuid();
        var assetId = Guid.NewGuid();
        var goalId = Guid.NewGuid();

        var (account, subCat, pm) = await CreateSeededAccountAsync(accountId, userId);
        ctx.Set<Account>().Add(account);

        var m1 = CreateMovement(account, pm, subCat, userId, 200m, MovementStatus.Accomplished, assetId: assetId, assetRole: AssetMovementRole.Contribution);
        var m2 = CreateMovement(account, pm, subCat, userId, 50m, MovementStatus.Accomplished, assetId: assetId, assetRole: AssetMovementRole.Expense, goalId: goalId);
        var m3 = CreateMovement(account, pm, subCat, userId, 75m, MovementStatus.Accomplished);
        ctx.Set<FinancialMovement>().AddRange(m1, m2, m3);
        await ctx.SaveChangesAsync(Token);

        var repo = new PlanningQueriesRepository(ctx);

        (await repo.GetAssetMovementSummariesAsync(accountId, DateTime.UtcNow.Year, [], Token)).Should().BeEmpty();
        var summaries = await repo.GetAssetMovementSummariesAsync(accountId, DateTime.UtcNow.Year,
            [new AssetMovementQueryItem(assetId, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-5))), new AssetMovementQueryItem(Guid.NewGuid(), DateOnly.FromDateTime(DateTime.UtcNow))], Token);
        summaries.Should().HaveCount(2);
        summaries[0].SumSinceValueDate.Should().Be(200m);
        summaries[0].YearExpenses.Should().Be(50m);

        (await repo.GetAssetMovementsAsync(accountId, assetId, Token)).Should().HaveCount(2);
        (await repo.GetGoalMovementsAsync(accountId, goalId, Token)).Should().ContainSingle();
        (await repo.GetFirstActivePaymentMethodIdAsync(accountId, Token)).Should().Be(pm.Id.Value);
        (await repo.GetFirstActiveNonCreditPaymentMethodIdAsync(accountId, Token)).Should().Be(pm.Id.Value);
        (await repo.IsActiveNonCreditPaymentMethodAsync(accountId, pm.Id.Value, Token)).Should().BeTrue();
        (await repo.IsActiveNonCreditPaymentMethodAsync(accountId, Guid.NewGuid(), Token)).Should().BeFalse();

        (await repo.LinkMovementsToAssetAsync(accountId, assetId, [], AssetMovementRole.Expense, Token)).Should().Be(0);
        (await repo.LinkMovementsToAssetAsync(accountId, assetId, [m3.Id.Value], AssetMovementRole.Expense, Token)).Should().Be(1);
        (await repo.UnlinkMovementsFromAssetAsync(accountId, assetId, [], Token)).Should().Be(0);
        (await repo.UnlinkMovementsFromAssetAsync(accountId, assetId, [m3.Id.Value], Token)).Should().Be(1);

        var searched = await repo.SearchMovementsForPlanningAsync(accountId, "Sample", DateTime.UtcNow.Year, DateTime.UtcNow.Month, true, Token);
        searched.Should().ContainSingle();

        var found = await repo.FindMatchingExpenseMovementAsync(accountId, 75m, DateOnly.FromDateTime(DateTime.UtcNow), subCat.Id.Value, Token);
        found.Should().NotBeNull();

        (await repo.GetMovementForPlanningAsync(accountId, m3.Id.Value, Token)).Should().NotBeNull();
        (await repo.GetMovementForPlanningAsync(accountId, Guid.NewGuid(), Token)).Should().BeNull();

        var taskId = Guid.NewGuid();
        await repo.LinkExistingMovementToTaskAsync(accountId, m3.Id.Value, taskId, assetId, AssetMovementRole.Expense, null, Token);
        await repo.LinkExistingMovementToTaskAsync(accountId, m3.Id.Value, taskId, null, null, goalId, Token);
        await repo.LinkExistingMovementToTaskAsync(accountId, Guid.NewGuid(), taskId, null, null, null, Token);
        await repo.UnlinkMovementFromTaskAsync(accountId, m3.Id.Value, Token);
        await repo.UnlinkMovementFromTaskAsync(accountId, Guid.NewGuid(), Token);

        (await repo.GetUnassignedTaskAssetMovementsAsync(Token)).Should().BeEmpty();
        (await repo.AssignRoleToTaskMovementsAsync([], AssetMovementRole.Expense, Token)).Should().Be(0);
        (await repo.AssignRoleToTaskMovementsAsync([m3.Id.Value], AssetMovementRole.Expense, Token)).Should().Be(0);

        await repo.ClearAssetReferencesAsync(accountId, assetId, Token);
        await repo.ClearGoalReferencesAsync(accountId, goalId, Token);
    }

    [Fact]
    public async Task AssetsServiceTypeLookup_AndBackfillJob_CoverBranches()
    {
        var invId = Guid.NewGuid();
        var propId = Guid.NewGuid();

        var okClient = new HttpClient(new StubHandler(_ =>
        {
            var payload = JsonSerializer.Serialize(new
            {
                data = new[] { new { id = invId, type = 0 }, new { id = propId, type = 1 } }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        })) { BaseAddress = new Uri("http://localhost/") };

        var lookup = new AssetsServiceTypeLookup(okClient);
        (await lookup.GetInvestmentAssetIdsAsync(Guid.NewGuid(), [], Token)).Should().BeEmpty();
        var ids = await lookup.GetInvestmentAssetIdsAsync(Guid.NewGuid(), [invId, propId], Token);
        ids.Should().BeEquivalentTo([invId]);

        var errLookup = new AssetsServiceTypeLookup(new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError))) { BaseAddress = new Uri("http://localhost/") });
        (await errLookup.GetInvestmentAssetIdsAsync(Guid.NewGuid(), [invId], Token)).Should().BeEmpty();

        var exLookup = new AssetsServiceTypeLookup(new HttpClient(new StubHandler(_ => throw new HttpRequestException("down"))) { BaseAddress = new Uri("http://localhost/") });
        (await exLookup.GetInvestmentAssetIdsAsync(Guid.NewGuid(), [invId], Token)).Should().BeEmpty();

        // Backfill job disabled
        var disabledConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Planning:RunTaskRoleBackfill"] = "false" }).Build();
        var scopeFactory = new Mock<IServiceScopeFactory>();
        var disabledJob = new TaskMovementRoleBackfillJob(scopeFactory.Object, disabledConfig, NullLogger<TaskMovementRoleBackfillJob>.Instance);
        await disabledJob.StartAsync(Token);
        await disabledJob.StopAsync(Token);

        // Backfill job enabled but throws -> caught & logged
        var enabledConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Planning:RunTaskRoleBackfill"] = "true" }).Build();
        _ = scopeFactory.Setup(x => x.CreateScope()).Throws(new InvalidOperationException("boom"));
        var enabledJob = new TaskMovementRoleBackfillJob(scopeFactory.Object, enabledConfig, NullLogger<TaskMovementRoleBackfillJob>.Instance);
        await enabledJob.StartAsync(Token);
        await enabledJob.StopAsync(Token);
    }

    [Fact]
    public async Task PlanningSupportController_NewPlanningEndpoints_DelegateToService()
    {
        var accountId = Guid.NewGuid();
        var user = new ApplicationUser(Guid.NewGuid(), "Users", true, "TenantA");

        var permissions = new Mock<Andor.Accounts.Application.Entitlements.IMemberPermissions>();
        var accounts = new Mock<IAccountQueriesRepository>();
        var entitlements = new Mock<IEntitlementService>();
        var planning = new Mock<IPlanningSupportService>();
        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(c => c.GetCurrentUser()).Returns(user);

        planning.Setup(p => p.UpdateExpectedMovementFromTaskAsync(It.IsAny<AccountId>(), It.IsAny<Guid>(), It.IsAny<UpdateExpectedMovementFromTaskInput>(), user, Token))
            .ReturnsAsync(ApplicationResult<object?>.Success(Data: new { updated = true }));
        planning.Setup(p => p.RealizeExpectedMovementAsync(It.IsAny<AccountId>(), It.IsAny<Guid>(), It.IsAny<RealizeExpectedMovementInput>(), user, Token))
            .ReturnsAsync(ApplicationResult<object?>.Success(Data: new { realized = true }));
        planning.Setup(p => p.RevertExpectedMovementAsync(It.IsAny<AccountId>(), It.IsAny<Guid>(), It.IsAny<RevertExpectedMovementInput>(), user, Token))
            .ReturnsAsync(ApplicationResult<object?>.Success(Data: new { reverted = true }));
        planning.Setup(p => p.DeleteExpectedMovementAsync(It.IsAny<AccountId>(), It.IsAny<Guid>(), user, Token))
            .ReturnsAsync(ApplicationResult<object?>.Success(Data: new { deleted = true }));
        planning.Setup(p => p.FindMatchingMovementAsync(It.IsAny<AccountId>(), It.IsAny<decimal>(), It.IsAny<DateOnly>(), It.IsAny<Guid>(), Token))
            .ReturnsAsync(ApplicationResult<MovementMatchOutput?>.Success(Data: null));
        planning.Setup(p => p.CreateInvestmentTransferAsync(It.IsAny<AccountId>(), It.IsAny<PlanningTransferInput>(), user, Token))
            .ReturnsAsync(ApplicationResult<PlanningTransferOutput?>.Success(Data: new PlanningTransferOutput(Guid.NewGuid(), Guid.NewGuid())));
        planning.Setup(p => p.UpdateInvestmentTransferAsync(It.IsAny<AccountId>(), It.IsAny<Guid>(), It.IsAny<PlanningTransferInput>(), user, Token))
            .ReturnsAsync(ApplicationResult<PlanningTransferOutput?>.Success(Data: new PlanningTransferOutput(Guid.NewGuid(), Guid.NewGuid())));
        planning.Setup(p => p.DeleteInvestmentTransferAsync(It.IsAny<AccountId>(), It.IsAny<Guid>(), user, Token))
            .ReturnsAsync(ApplicationResult<object?>.Success(Data: new { deleted = true }));

        var controller = new PlanningSupportController(
            permissions.Object, accounts.Object, entitlements.Object, planning.Object, currentUser.Object);

        Assert.NotNull(await controller.UpdateExpectedMovement(accountId, Guid.NewGuid(),
            new UpdateExpectedMovementFromTaskInput("T", DateTime.UtcNow, 10m, Guid.NewGuid()), Token));
        Assert.NotNull(await controller.RealizeExpectedMovement(accountId, Guid.NewGuid(),
            new RealizeExpectedMovementInput(10m, DateTime.UtcNow), Token));
        Assert.NotNull(await controller.RevertExpectedMovement(accountId, Guid.NewGuid(),
            new RevertExpectedMovementInput(false), Token));
        Assert.NotNull(await controller.DeleteExpectedMovement(accountId, Guid.NewGuid(), Token));
        Assert.NotNull(await controller.MatchMovement(accountId, 10m, DateOnly.FromDateTime(DateTime.UtcNow), Guid.NewGuid(), Token));
        var transferInput = new PlanningTransferInput(Guid.NewGuid(), "deposit", 100m, DateTime.UtcNow, Guid.NewGuid(), "Aporte");
        Assert.NotNull(await controller.CreateTransfer(accountId, transferInput, Token));
        Assert.NotNull(await controller.UpdateTransfer(accountId, Guid.NewGuid(), transferInput, Token));
        Assert.NotNull(await controller.DeleteTransfer(accountId, Guid.NewGuid(), Token));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}
