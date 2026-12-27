using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.TestsUtil;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Accounts.Infrastructure.Tests;

/// <summary>
/// Exercises <see cref="CommandsAccountRepository"/> against a real EF Core model (InMemory
/// provider) instead of mocking <see cref="AccountsContext"/>, so mapping/config mistakes
/// (missing Includes, wrong Upsert semantics, soft-delete query filters) surface here rather
/// than only in production. Every test opens its own uniquely named database, and read-back
/// assertions use a *separate* context/repository instance to mirror how the app actually
/// works: each Akka command handler resolves a fresh DI scope (see AreaActor/AccountActor's
/// Loading state in CLAUDE.md) rather than reusing the context that wrote the data.
/// </summary>
public class CommandsAccountRepositoryTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();

    private AccountsContext CreateContext()
        => new(InMemoryDbContextOptionsFactory.Create<AccountsContext>(_databaseName));

    [Fact]
    public async Task GetByIdAsync_WhenAccountDoesNotExist_ReturnsNull()
    {
        var repository = new CommandsAccountRepository(CreateContext());

        var result = await repository.GetByIdAsync(AccountId.New(), CancellationToken.None);

        result.Should().BeNull();
    }

    [Fact]
    public async Task PersistAsync_WhenAccountIsNew_InsertsAggregateWithOwnerMemberAndCurrency()
    {
        var (_, account) = await CreateValidAccountAsync();
        var ownerId = account!.Members.Single().UserId;

        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, CancellationToken.None);

        var persisted = await new CommandsAccountRepository(CreateContext())
            .GetByIdAsync(account.Id, CancellationToken.None);

        persisted.Should().NotBeNull();
        persisted!.Name.Should().Be(account.Name);
        persisted.Currency.Iso.Should().Be("USD");
        persisted.Members.Should().ContainSingle(m => m.UserId == ownerId);
    }

    [Fact]
    public async Task GetByIdAsync_LoadsCategoriesPaymentMethodsAndInvitesThroughIncludes()
    {
        var (_, account) = await CreateValidAccountAsync();
        var ownerId = account!.Members.Single().UserId;

        account.CreateCustomCategory(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), MovementType.MoneyDeposit, ownerId);
        account.CreateCustomPaymentMethod(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(),
            Andor.Accounts.Domain.PaymentMethods.PaymentMethodKind.Cash, null, null, ownerId);
        account.InviteMemberByUser(Guid.NewGuid(), PermissionType.Viewer, ownerId);

        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, CancellationToken.None);

        var persisted = await new CommandsAccountRepository(CreateContext())
            .GetByIdAsync(account.Id, CancellationToken.None);

        persisted!.Categories.Should().ContainSingle();
        persisted.PaymentMethods.Should().ContainSingle();
        persisted.Invites.Should().ContainSingle();
    }

    [Fact]
    public async Task GetByIdAsync_RoundTrips_OwnerPermission_Correctly()
    {
        // Regression test for the PermissionType key collision (Editor/Owner used to share key
        // 2): Enumeration.GetByKey always resolved the first declared match (Editor), so an
        // Owner persisted before the fix would silently come back as Editor after a round-trip.
        var (_, account) = await CreateValidAccountAsync();
        var ownerId = account!.Members.Single().UserId;

        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, CancellationToken.None);

        var persisted = await new CommandsAccountRepository(CreateContext())
            .GetByIdAsync(account.Id, CancellationToken.None);

        persisted!.Members.Single(m => m.UserId == ownerId).PermissionType.Should().Be(PermissionType.Owner);
    }

    [Fact]
    public async Task GetByIdAsync_RoundTrips_AcceptedInviteWithOwnerPermission()
    {
        var (_, account) = await CreateValidAccountAsync();
        var ownerId = account!.Members.Single().UserId;

        var email = new Email("newowner@example.com");
        account.InviteMemberByEmail(email, PermissionType.Owner, ownerId);

        var newUserId = UserId.New();
        var inviteId = account.Invites.Single().Id;
        account.RespondInvite(inviteId, newUserId.Value, email.Value);

        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, CancellationToken.None);

        var persisted = await new CommandsAccountRepository(CreateContext())
            .GetByIdAsync(account.Id, CancellationToken.None);

        persisted!.Members.Should().HaveCount(2);
        persisted.Members.Single(m => m.UserId == newUserId.Value).PermissionType.Should().Be(PermissionType.Owner);
        persisted.Invites.Single().IsAccepted.Should().BeTrue();
    }

    [Fact]
    public async Task PersistAsync_WhenAccountAlreadyExists_UpdatesInPlaceInsteadOfInsertingDuplicate()
    {
        var (_, account) = await CreateValidAccountAsync();
        var ownerId = account!.Members.Single().UserId;
        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, CancellationToken.None);

        // Simulates a second command hitting the same aggregate: a fresh scope loads it,
        // mutates it, and saves it back — the same shape as the ManagerActor->Actor pattern.
        var secondScopeContext = CreateContext();
        var secondScopeRepository = new CommandsAccountRepository(secondScopeContext);
        var loadedAccount = await secondScopeRepository.GetByIdAsync(account!.Id, CancellationToken.None);
        loadedAccount!.SoftDelete(ownerId);
        await secondScopeRepository.PersistAsync(loadedAccount, CancellationToken.None);

        await using var verifyContext = CreateContext();
        var rowCount = await verifyContext.Set<Account>()
            .IgnoreQueryFilters()
            .CountAsync(x => x.Id == account.Id, TestContext.Current.CancellationToken);

        rowCount.Should().Be(1);
    }

    [Fact]
    public async Task GetByIdAsync_WhenAccountIsSoftDeleted_IsHiddenByTheGlobalQueryFilter()
    {
        var (_, account) = await CreateValidAccountAsync();
        var ownerId = account!.Members.Single().UserId;
        account.SoftDelete(ownerId);

        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, CancellationToken.None);

        var persisted = await new CommandsAccountRepository(CreateContext())
            .GetByIdAsync(account.Id, CancellationToken.None);

        persisted.Should().BeNull();
    }

    [Fact]
    public async Task UpsertFinancialMovement_WhenEditedUsingSubCategoryLoadedInADifferentContext_DoesNotThrowTrackingConflict()
    {
        // Mirrors AccountActor.HandleEditFinancialMovementAsync: the movement is loaded (tracking
        // its own SubCategory/PaymentMethod/Account) in one context, but the SubCategory/PaymentMethod
        // instances used to apply the edit come from the Account aggregate, which was loaded in a
        // completely separate context (the actor's Loading scope) — different CLR instances for the
        // same underlying rows, which used to make EF's identity map throw on Upsert/Persist.
        var (_, account) = await CreateValidAccountAsync();
        var ownerId = account!.Members.Single().UserId;

        account.CreateCustomCategory(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), MovementType.MoneyDeposit, ownerId);
        var category = account.Categories.Single().Category;

        account.CreateCustomPaymentMethod(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(),
            Andor.Accounts.Domain.PaymentMethods.PaymentMethodKind.Cash, null, null, ownerId);
        var paymentMethod = account.PaymentMethods.Single().PaymentMethod;

        account.CreateCustomSubCategory(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), category, null, ownerId);

        // Persist the account with its category/payment method/subcategory first, as a standalone
        // step — mirrors SeedAccountDefaultsCommand completing before any financial movement exists.
        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, CancellationToken.None);

        // Load fresh (simulates the actor's _account) and add a movement, exactly like
        // AccountActor.HandleAddFinancialMovementAsync: reuse the SubCategory/PaymentMethod
        // instances hanging off the loaded account, then persist through a *different*, fresh scope.
        var addLoadRepository = new CommandsAccountRepository(CreateContext());
        var accountForAdd = await addLoadRepository.GetByIdAsync(account.Id, CancellationToken.None);
        var subCategoryForAdd = accountForAdd!.SubCategories.Single().SubCategory;
        var paymentMethodForAdd = accountForAdd.PaymentMethods.Single().RequiredPaymentMethod;

        var (_, movement) = FinancialMovement.Create(Andor.Accounts.Domain.FinancialMovements.ValueObjects.FinancialMovementId.New(),
            new MovementDetails(DateTime.UtcNow, "initial", "initial", 10m, paymentMethodForAdd, MovementStatus.Expected,
                SubCategory: subCategoryForAdd), accountForAdd, ownerId, DateTime.UtcNow);
        _ = accountForAdd.AddFinancialMovement(movement!, ownerId);

        var addPersistRepository = new CommandsAccountRepository(CreateContext());
        await addPersistRepository.UpsertFinancialMovement(movement!, CancellationToken.None);
        await addPersistRepository.PersistAsync(accountForAdd, CancellationToken.None);

        var editRepository = new CommandsAccountRepository(CreateContext());
        var loadedMovement = await editRepository.GetFinancialMovementByIdAsync(movement!.Id, CancellationToken.None);

        var accountScopeRepository = new CommandsAccountRepository(CreateContext());
        var loadedAccount = await accountScopeRepository.GetByIdAsync(account.Id, CancellationToken.None);
        var accountSubCategory = loadedAccount!.SubCategories.Single();
        var accountPaymentMethod = loadedAccount.PaymentMethods.Single();

        accountSubCategory.SubCategory.Should().NotBeSameAs(loadedMovement!.SubCategory);

        var editResult = loadedMovement!.Update(
            new MovementDetails(DateTime.UtcNow, loadedMovement.Name, "edited", 20m, accountPaymentMethod.RequiredPaymentMethod,
                MovementStatus.Accomplished, SubCategory: accountSubCategory.SubCategory), ownerId, DateTime.UtcNow);

        editResult.IsSuccess.Should().BeTrue();

        var act = async () =>
        {
            await editRepository.UpsertFinancialMovement(loadedMovement, CancellationToken.None);
            await editRepository.PersistAsync(loadedAccount, CancellationToken.None);
        };

        await act.Should().NotThrowAsync();

        var persisted = await new CommandsAccountRepository(CreateContext())
            .GetFinancialMovementByIdAsync(movement.Id, CancellationToken.None);

        persisted!.Value.Should().Be(20m);
        persisted.Status.Should().Be(MovementStatus.Accomplished);
    }

    [Fact]
    public async Task CountMovementsAsync_LeavesOutTheDeletedOnes()
    {
        var (_, account) = await CreateValidAccountAsync();
        var ownerId = account!.Members.Single().UserId;
        account.CreateCustomCategory(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), MovementType.MoneySpending, ownerId);
        account.CreateCustomPaymentMethod(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(),
            Andor.Accounts.Domain.PaymentMethods.PaymentMethodKind.Cash, null, null, ownerId);
        account.CreateCustomSubCategory(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(),
            account.Categories.Single().Category, null, ownerId);
        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, CancellationToken.None);

        var loadRepository = new CommandsAccountRepository(CreateContext());
        var loaded = (await loadRepository.GetByIdAsync(account.Id, CancellationToken.None))!;
        var subCategory = loaded.SubCategories.Single();
        var paymentMethod = loaded.PaymentMethods.Single();
        var (_, movement) = FinancialMovement.Create(Andor.Accounts.Domain.FinancialMovements.ValueObjects.FinancialMovementId.New(),
            new MovementDetails(DateTime.UtcNow, "initial", null, 10m, paymentMethod.RequiredPaymentMethod, MovementStatus.Accomplished,
                SubCategory: subCategory.SubCategory), loaded, ownerId, DateTime.UtcNow);
        var addRepository = new CommandsAccountRepository(CreateContext());
        await addRepository.UpsertFinancialMovement(movement!, CancellationToken.None);
        await addRepository.PersistAsync(loaded, CancellationToken.None);

        Task<long> CountAsync() => new CommandsAccountRepository(CreateContext())
            .CountMovementsAsync(account.Id, [subCategory.SubCategoryId], null, CancellationToken.None);
        (await CountAsync()).Should().Be(1);

        var deleteContext = CreateContext();
        var toDelete = await deleteContext.Set<FinancialMovement>().SingleAsync();
        _ = toDelete.Delete(ownerId, DateTime.UtcNow);
        await deleteContext.SaveChangesAsync();

        (await CountAsync()).Should().Be(0);
    }

    private static async Task<(DomainResult result, Account? account)> CreateValidAccountAsync()
    {
        var validatorMock = new Mock<IAccountValidator>();
        validatorMock
            .Setup(v => v.ValidateCreationAsync(It.IsAny<Account>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Notification>());

        var (_, currency) = Currency.New(GeneralFixture.GetValidName(), "USD", "$");

        return await Account.NewAsync(
            AccountId.New(),
            GeneralFixture.GetValidName(),
            GeneralFixture.GetValidDescription(),
            currency!,
            Guid.NewGuid(),
            validatorMock.Object,
            CancellationToken.None);
    }
}
