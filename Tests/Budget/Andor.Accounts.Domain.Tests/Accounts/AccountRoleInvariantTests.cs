using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Currencies;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.Users;
using Andor.Foundation.Domain.ValuesObjects;
using Moq;

namespace Andor.Accounts.Domain.Tests.Accounts;

/// <summary>
/// What the aggregate still enforces after the role permission matrix moved to the API (ADR-0010): membership, the
/// billing owner, and that only an Owner grants or removes the Owner role.
/// </summary>
public class AccountRoleInvariantTests
{
    private readonly Mock<IAccountValidator> _validatorMock = AccountFixture.CreateDefaultValidator();

    [Fact]
    public async Task NewAccount_MakesTheCreatorTheBillingOwner()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);

        var owner = Assert.Single(account!.Members);
        Assert.Equal(owner.UserId, account.BillingOwnerUserId);
    }

    [Fact]
    public async Task InviteAsOwner_ByANonOwner_IsRejected()
    {
        var (account, _, editorId) = await AccountFixture.CreateAccountWithAdditionalMemberAsync(PermissionType.Editor, _validatorMock, TestContext.Current.CancellationToken);

        var result = account.InviteMemberByEmail(new Email("someone@example.com"), PermissionType.Owner, editorId);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.OnlyOwnerCanInviteMembers);
    }

    [Fact]
    public async Task InviteAsEditor_ByAnEditor_IsLeftToTheRoleMatrix()
    {
        var (account, _, editorId) = await AccountFixture.CreateAccountWithAdditionalMemberAsync(PermissionType.Editor, _validatorMock, TestContext.Current.CancellationToken);

        var result = account.InviteMemberByEmail(new Email("someone@example.com"), PermissionType.Editor, editorId);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task RemovingAnOwner_ByANonOwner_IsRejected()
    {
        var (account, ownerId, editorId) = await AccountFixture.CreateAccountWithAdditionalMemberAsync(PermissionType.Editor, _validatorMock, TestContext.Current.CancellationToken);

        var result = account.RemoveMember(new User { Id = ownerId }, editorId);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.OnlyOwnerCanInviteMembers);
        Assert.Contains(account.Members, m => m.UserId == ownerId);
    }

    [Fact]
    public async Task UpdateDetails_ByANonMember_IsRejected()
    {
        var (_, account) = await AccountFixture.CreateValidAccountAsync(_validatorMock, cancellationToken: TestContext.Current.CancellationToken);
        _ = _validatorMock
            .Setup(v => v.ValidateUpdateAsync(It.IsAny<Account>(), It.IsAny<Name>(), It.IsAny<Description>(),
                It.IsAny<Currency>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Notification>());

        var result = await account!.UpdateAccountDetailsAsync(new Name("Renamed"), new Description("x"), account.Currency,
            Guid.NewGuid(), _validatorMock.Object, CancellationToken.None);

        Assert.Contains(result.Errors, e => e.Error == AccountErrorCode.UserNotMember);
    }
}
