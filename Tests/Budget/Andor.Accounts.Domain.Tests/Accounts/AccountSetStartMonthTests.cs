using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.DomainEvents;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.PermissionTypes;
using Moq;

namespace Andor.Accounts.Domain.Tests.Accounts;

public class AccountSetStartMonthTests
{
    private readonly Mock<IAccountValidator> _validatorMock = AccountFixture.CreateDefaultValidator();

    [Fact]
    public async Task SetStartMonth_ByMember_SetsYearAndMonthAndRaisesEvent()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First(m => m.PermissionType == PermissionType.Owner).UserId;
        var year = DateTime.UtcNow.Year;

        var result = account.SetStartMonth(year, 3, ownerId);

        Assert.True(result.IsSuccess);
        Assert.Equal(year, account.StartYear!.Value.Value);
        Assert.Equal(3, account.StartMonth!.Value.Value);
        var domainEvent = Assert.Single(account.Events.OfType<AccountStartMonthSetDomainEvent>());
        Assert.Equal(3, domainEvent.Month);
        Assert.Equal(year, domainEvent.Year);
    }

    [Fact]
    public async Task SetStartMonth_NextYear_IsAccepted()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;

        var result = account.SetStartMonth(DateTime.UtcNow.Year + 1, 1, ownerId);

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public async Task SetStartMonth_WithInvalidMonth_ReturnsFailure(int month)
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;

        var result = account.SetStartMonth(DateTime.UtcNow.Year, month, ownerId);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.InvalidStartMonth));
        Assert.Null(account.StartMonth);
        Assert.Empty(account.Events.OfType<AccountStartMonthSetDomainEvent>());
    }

    [Fact]
    public async Task SetStartMonth_TooFarInTheFuture_ReturnsFailure()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);
        var ownerId = account!.Members.First().UserId;

        var result = account.SetStartMonth(DateTime.UtcNow.Year + 2, 1, ownerId);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.InvalidStartMonth));
    }

    [Fact]
    public async Task SetStartMonth_ByNonMember_ReturnsFailure()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);

        var result = account!.SetStartMonth(DateTime.UtcNow.Year, 5, Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(AccountErrorCode.UserNotMember));
        Assert.Null(account.StartYear);
    }
}
