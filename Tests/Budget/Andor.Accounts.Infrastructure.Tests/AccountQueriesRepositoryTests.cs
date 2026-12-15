using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users.ValueObjects;
using Andor.Accounts.Infrastructure.Context;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Queries;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.TestsUtil;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Andor.Accounts.Infrastructure.Tests;

/// <summary>
/// The read methods of <see cref="AccountQueriesRepository"/> against a real EF Core model (InMemory provider): the parts
/// asked for are loaded exactly as <c>GetByIdAsync</c> loads them, the others stay empty, and membership, soft deletes and
/// unknown accounts behave as before.
/// </summary>
public class AccountQueriesRepositoryTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private Guid _currentUser = Guid.NewGuid();
    // not signed in = the system (a consumer or a job): the reads are not limited to the accounts of a user
    private bool _authenticated;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private AccountsContext CreateContext()
        => new(InMemoryDbContextOptionsFactory.Create<AccountsContext>(_databaseName));

    private AccountQueriesRepository Repository()
    {
        var user = new Mock<ICurrentUserService>();
        _ = user.Setup(x => x.GetCurrentUser()).Returns(new ApplicationUser(_currentUser, "Users", _authenticated, "TenantA"));
        return new AccountQueriesRepository(CreateContext(), user.Object);
    }

    private sealed record Seed(Account Account, Guid Owner, Guid Member, Guid Invited);

    /// <summary>An account with two categories, two subcategories, two payment methods, a second member and a pending invite.</summary>
    private async Task<Seed> SeedAsync()
    {
        var validator = new Mock<IAccountValidator>();
        _ = validator.Setup(v => v.ValidateCreationAsync(It.IsAny<Account>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var (_, currency) = Currency.New(GeneralFixture.GetValidName(), "USD", "$");
        var owner = Guid.NewGuid();
        var (_, account) = await Account.NewAsync(AccountId.New(), GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(),
            currency!, owner, validator.Object, Token);
        var member = Guid.NewGuid();
        var invited = Guid.NewGuid();
        _ = account!.InviteMemberByUser(UserId.Load(member), PermissionType.Editor, owner);
        _ = account.RespondInvite(account.Invites.Single(x => x.UserId == member).Id, member);
        _ = account.InviteMemberByUser(UserId.Load(invited), PermissionType.Viewer, owner);

        _ = account.CreateCustomCategory(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), MovementType.MoneyDeposit, owner);
        _ = account.CreateCustomCategory(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), MovementType.MoneySpending, owner);
        _ = account.CreateCustomPaymentMethod(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), PaymentMethodKind.Cash,
            null, null, owner);
        _ = account.CreateCustomPaymentMethod(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), PaymentMethodKind.Debit,
            null, null, owner);
        foreach (var link in account.Categories.ToList())
        {
            _ = account.CreateCustomSubCategory(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(), link.Category, null, owner);
        }

        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, Token);
        return new Seed(account, owner, member, invited);
    }

    [Fact]
    public async Task GetPartialAsync_WithEveryPart_LoadsWhatGetByIdAsyncLoads()
    {
        var seed = await SeedAsync();

        var full = await Repository().GetByIdAsync(seed.Account.Id, Token);
        var partial = await Repository().GetPartialAsync(seed.Account.Id,
            AccountParts.Classification | AccountParts.Members | AccountParts.Invites, Token);

        partial!.Name.Should().Be(full!.Name);
        partial.BillingOwnerUserId.Should().Be(full.BillingOwnerUserId);
        partial.Currency.Iso.Should().Be("USD");
        partial.Categories.Select(x => (x.CategoryId, x.Category?.Name)).Should().BeEquivalentTo(full.Categories.Select(x => (x.CategoryId, x.Category?.Name)));
        partial.SubCategories.Select(x => (x.SubCategoryId, x.SubCategory?.Category?.Id))
            .Should().BeEquivalentTo(full.SubCategories.Select(x => (x.SubCategoryId, x.SubCategory?.Category?.Id)));
        partial.PaymentMethods.Select(x => (x.PaymentMethodId, x.PaymentMethod?.Kind))
            .Should().BeEquivalentTo(full.PaymentMethods.Select(x => (x.PaymentMethodId, x.PaymentMethod?.Kind)));
        partial.Members.Select(x => x.UserId).Should().BeEquivalentTo(full.Members.Select(x => x.UserId));
        partial.Invites.Select(x => x.Id).Should().BeEquivalentTo(full.Invites.Select(x => x.Id));
        partial.Categories.Should().HaveCount(2);
        partial.SubCategories.Should().HaveCount(2);
        partial.PaymentMethods.Should().HaveCount(2);
        partial.Members.Should().HaveCount(2);
        partial.Invites.Should().NotBeEmpty();
    }

    [Fact]
    public async Task GetPartialAsync_LeavesThePartsNotAskedForEmpty()
    {
        var seed = await SeedAsync();

        var none = await Repository().GetPartialAsync(seed.Account.Id, AccountParts.None, Token);
        var categories = await Repository().GetPartialAsync(seed.Account.Id, AccountParts.Categories, Token);

        none!.BillingOwnerUserId.Should().Be(seed.Owner);
        none.Categories.Should().BeEmpty();
        none.SubCategories.Should().BeEmpty();
        none.PaymentMethods.Should().BeEmpty();
        none.Members.Should().BeEmpty();
        none.Invites.Should().BeEmpty();
        categories!.Categories.Should().HaveCount(2).And.OnlyContain(x => x.Category != null);
        categories.SubCategories.Should().BeEmpty();
        categories.PaymentMethods.Should().BeEmpty();
    }

    [Fact]
    public async Task GetPartialAsync_OfAnUnknownOrSoftDeletedAccount_ReturnsNull()
    {
        var seed = await SeedAsync();
        _ = seed.Account.SoftDelete(seed.Owner);
        await new CommandsAccountRepository(CreateContext()).PersistAsync(seed.Account, Token);

        (await Repository().GetPartialAsync(AccountId.New(), AccountParts.None, Token)).Should().BeNull();
        (await Repository().GetPartialAsync(seed.Account.Id, AccountParts.Classification, Token)).Should().BeNull();
    }

    [Fact]
    public async Task GetPartialAsync_DoesNotLoadCategoriesPaymentMethodsAndSubCategoriesDeletedAfterwards()
    {
        var seed = await SeedAsync();
        var actor = await new CommandsAccountRepository(CreateContext()).GetByIdAsync(seed.Account.Id, Token);
        var category = actor!.Categories.First().Category!;
        var paymentMethod = actor.PaymentMethods.First().PaymentMethod!;
        _ = actor.DeleteCategory(category.Id, 0, seed.Owner);
        _ = actor.DeletePaymentMethod(paymentMethod.Id, 0, seed.Owner);
        await new CommandsAccountRepository(CreateContext()).PersistAsync(actor, Token);

        var full = await Repository().GetByIdAsync(seed.Account.Id, Token);
        var partial = await Repository().GetPartialAsync(seed.Account.Id, AccountParts.Classification, Token);

        partial!.Categories.Select(x => x.CategoryId).Should().BeEquivalentTo(full!.Categories.Select(x => x.CategoryId));
        partial.SubCategories.Select(x => x.SubCategoryId).Should().BeEquivalentTo(full.SubCategories.Select(x => x.SubCategoryId));
        partial.PaymentMethods.Select(x => x.PaymentMethodId).Should().BeEquivalentTo(full.PaymentMethods.Select(x => x.PaymentMethodId));
        partial.Categories.Where(x => x.Category is { IsDeleted: false }).Should().ContainSingle();
        partial.PaymentMethods.Where(x => x.PaymentMethod is { IsDeleted: false }).Should().ContainSingle();
    }

    [Fact]
    public async Task GetPartialForMemberAsync_ReturnsTheAccountOnlyToItsMembers()
    {
        var seed = await SeedAsync();

        (await Repository().GetPartialForMemberAsync(seed.Account.Id, seed.Owner, AccountParts.Categories, Token))!
            .Categories.Should().HaveCount(2);
        (await Repository().GetPartialForMemberAsync(seed.Account.Id, seed.Member, AccountParts.None, Token)).Should().NotBeNull();
        (await Repository().GetPartialForMemberAsync(seed.Account.Id, seed.Invited, AccountParts.None, Token)).Should().BeNull();
        (await Repository().GetPartialForMemberAsync(seed.Account.Id, Guid.NewGuid(), AccountParts.Classification, Token)).Should().BeNull();
        (await Repository().GetPartialForMemberAsync(AccountId.New(), seed.Owner, AccountParts.None, Token)).Should().BeNull();
    }

    [Fact]
    public async Task GetPartialForMemberAsync_OfASoftDeletedAccount_ReturnsNull()
    {
        var seed = await SeedAsync();
        _ = seed.Account.SoftDelete(seed.Owner);
        await new CommandsAccountRepository(CreateContext()).PersistAsync(seed.Account, Token);

        (await Repository().GetPartialForMemberAsync(seed.Account.Id, seed.Owner, AccountParts.None, Token)).Should().BeNull();
    }

    [Fact]
    public async Task ForASignedInUser_TheReadsAreLimitedToTheAccountsTheyBelongTo()
    {
        var mine = await SeedAsync();
        var theirs = await SeedAsync();
        _authenticated = true;

        _currentUser = mine.Member;
        (await Repository().GetByIdAsync(mine.Account.Id, Token)).Should().NotBeNull();
        (await Repository().GetPartialAsync(mine.Account.Id, AccountParts.Categories, Token)).Should().NotBeNull();
        (await Repository().GetByIdAsync(theirs.Account.Id, Token)).Should().BeNull();
        (await Repository().GetPartialAsync(theirs.Account.Id, AccountParts.Categories, Token)).Should().BeNull();

        // an invite that was not answered is not a membership
        _currentUser = mine.Invited;
        (await Repository().GetByIdAsync(mine.Account.Id, Token)).Should().BeNull();
        (await Repository().GetPartialAsync(mine.Account.Id, AccountParts.None, Token)).Should().BeNull();
    }

    [Fact]
    public async Task IsMemberOfAccountAsync_IsTrueOnlyForMembersOfAnAccountThatIsNotDeleted()
    {
        var seed = await SeedAsync();

        (await Repository().IsMemberOfAccountAsync(seed.Account.Id, seed.Owner, Token)).Should().BeTrue();
        (await Repository().IsMemberOfAccountAsync(seed.Account.Id, seed.Member, Token)).Should().BeTrue();
        (await Repository().IsMemberOfAccountAsync(seed.Account.Id, seed.Invited, Token)).Should().BeFalse();
        (await Repository().IsMemberOfAccountAsync(AccountId.New(), seed.Owner, Token)).Should().BeFalse();

        _ = seed.Account.SoftDelete(seed.Owner);
        await new CommandsAccountRepository(CreateContext()).PersistAsync(seed.Account, Token);

        (await Repository().IsMemberOfAccountAsync(seed.Account.Id, seed.Owner, Token)).Should().BeFalse();
    }

    [Fact]
    public async Task SearchAsync_ReturnsTheAccountsOfTheLoggedUserOnly_AndCountsThem()
    {
        var mine = await SeedAsync();
        _ = await SeedAsync();
        _ = await SeedAsync();
        _currentUser = mine.Member;

        var page = await Repository().SearchAsync(new SearchInput { Page = 0, PerPage = 10 }, Token);

        page.Total.Should().Be(1);
        var account = page.Items.Should().ContainSingle().Subject;
        account.Id.Should().Be(mine.Account.Id);
        account.Currency.Iso.Should().Be("USD");
        account.Members.Should().HaveCount(2);
        account.Invites.Should().NotBeEmpty();
        account.Categories.Should().BeEmpty();
        account.PaymentMethods.Should().BeEmpty();
    }

    [Fact]
    public async Task SearchAsync_PagesOverTheUsersAccounts_NotOverAllAccounts()
    {
        var first = await SeedAsync();
        for (var i = 0; i < 3; i++)
        {
            _ = await SeedAsync();
        }

        _currentUser = first.Owner;
        var page = await Repository().SearchAsync(new SearchInput { Page = 1, PerPage = 1 }, Token);

        page.Total.Should().Be(1);
        page.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetMovementDateRangesAsync_ReturnsTheFirstAndLastDatePerAccount_AndNothingForAccountsWithoutMovements()
    {
        var withMovements = await SeedAsync();
        var without = await SeedAsync();
        var early = new DateTime(2025, 1, 5, 12, 0, 0, DateTimeKind.Utc);
        var late = new DateTime(2025, 8, 20, 12, 0, 0, DateTimeKind.Utc);
        await AddMovementAsync(withMovements, late);
        await AddMovementAsync(withMovements, early);

        var ranges = await Repository().GetMovementDateRangesAsync([withMovements.Account.Id, without.Account.Id], Token);

        ranges.Should().ContainSingle();
        ranges[withMovements.Account.Id].Should().Be(new MovementDateRange(early, late));
        (await Repository().GetMovementDateRangesAsync([], Token)).Should().BeEmpty();
    }

    private async Task AddMovementAsync(Seed seed, DateTime date)
    {
        var loaded = await new CommandsAccountRepository(CreateContext()).GetByIdAsync(seed.Account.Id, Token);
        var sub = loaded!.SubCategories.First().SubCategory!;
        var method = loaded.PaymentMethods.First().RequiredPaymentMethod;
        var (_, movement) = FinancialMovement.Create(FinancialMovementId.New(),
            new MovementDetails(date, "m", "m", 10m, method, MovementStatus.Expected, SubCategory: sub), loaded, seed.Owner, date);
        _ = loaded.AddFinancialMovement(movement!, seed.Owner);
        var repository = new CommandsAccountRepository(CreateContext());
        await repository.UpsertFinancialMovement(movement!, Token);
        await repository.PersistAsync(loaded, Token);
    }
}
