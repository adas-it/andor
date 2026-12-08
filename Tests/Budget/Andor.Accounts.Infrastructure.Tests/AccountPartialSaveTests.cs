using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Foundation.Infrastructure.Outbox;
using Andor.TestsUtil;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;

namespace Andor.Accounts.Infrastructure.Tests;

/// <summary>The save only touches what the pending events changed.</summary>
public sealed class AccountPartialSaveTests
{
    private readonly string _databaseName = Guid.NewGuid().ToString();
    private readonly Written _written = new();

    private sealed class Written : SaveChangesInterceptor
    {
        public List<string> Entities { get; } = [];

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Entities.Clear();
            Entities.AddRange(eventData.Context!.ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
                .Select(e => e.Metadata.ClrType.Name));
            return ValueTask.FromResult(result);
        }
    }

    private AccountsContext CreateContext()
        => new(new DbContextOptionsBuilder<AccountsContext>()
            .UseInMemoryDatabase(_databaseName)
            .AddInterceptors(_written)
            .Options);

    private async Task<(Account Account, Guid Owner)> SavedAccountAsync()
    {
        var validator = new Mock<IAccountValidator>();
        validator.Setup(x => x.ValidateCreationAsync(It.IsAny<Account>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Notification>());
        var currency = Currency.New("US Dollar", "USD", "$").Item2!;
        var owner = Guid.NewGuid();
        var (_, account) = await Account.NewAsync(AccountId.New(), GeneralFixture.GetValidName(),
            GeneralFixture.GetValidDescription(), currency, owner, validator.Object, CancellationToken.None);
        _ = account!.CreateCustomCategory(GeneralFixture.GetValidName(), GeneralFixture.GetValidDescription(),
            MovementType.MoneyDeposit, owner);

        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, CancellationToken.None);
        return (account, owner);
    }

    [Fact]
    public async Task AMovementChange_WritesOnlyTheAccountTimeAndTheEvent()
    {
        var (account, owner) = await SavedAccountAsync();

        account.RaiseFinancialMovementsImported(Guid.NewGuid(), 1, 0, "file.csv", owner);
        Assert.Equal(AccountWrite.None, AccountChanges.Of(account));

        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, CancellationToken.None);

        _written.Entities.Should().BeEquivalentTo([nameof(Account), nameof(OutboxMessage)]);
        Assert.Empty(account.Events);
    }

    [Fact]
    public async Task AClassificationChange_SavesOnlyThatClassification()
    {
        var (account, owner) = await SavedAccountAsync();
        var category = account.Categories.Single().CategoryId;

        Assert.True(account.SetCategoryActive(category, false, owner).IsSuccess);
        Assert.Equal(AccountWrite.Root | AccountWrite.Categories, AccountChanges.Of(account));

        await new CommandsAccountRepository(CreateContext()).PersistAsync(account, CancellationToken.None);

        _written.Entities.Should().NotContain(nameof(AccountUser)).And.Contain(nameof(AccountCategory));
        var persisted = await new CommandsAccountRepository(CreateContext()).GetByIdAsync(account.Id, CancellationToken.None);
        persisted!.Categories.Single().IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task AMemberChange_SavesTheMembers()
    {
        var (account, owner) = await SavedAccountAsync();

        _ = account.InviteMemberByUser(Guid.NewGuid(), Andor.Accounts.Domain.PermissionTypes.PermissionType.Viewer, owner);
        Assert.Equal(AccountWrite.Root | AccountWrite.Members, AccountChanges.Of(account));
    }
}
