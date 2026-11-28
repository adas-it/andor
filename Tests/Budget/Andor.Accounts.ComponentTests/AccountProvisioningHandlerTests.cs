using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Service.Consumers;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.ComponentTests;

public sealed class AccountProvisioningHandlerTests(AccountsApiFactory factory) : IClassFixture<AccountsApiFactory>
{
    private async Task<AccountProvisioningResult> HandleAsync(AccountProvisioningRequestedMessage? message)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AccountProvisioningHandler>()
            .HandleAsync(message, CancellationToken.None);
    }

    private async Task<bool> HasAccountAsync(Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>()
            .UserHasAnyAccountAsync(userId, CancellationToken.None);
    }

    [Fact]
    public async Task NewUser_GetsAPersonalAccount()
    {
        var userId = Guid.NewGuid();

        var result = await HandleAsync(new(userId, "ana@example.com", "Ana"));

        _ = result.Outcome.Should().Be(AccountProvisioningOutcome.Created);
        _ = (await HasAccountAsync(userId)).Should().BeTrue();
    }

    [Fact]
    public async Task RedeliveredMessage_DoesNotCreateASecondAccount()
    {
        var userId = Guid.NewGuid();
        _ = await HandleAsync(new(userId, "bia@example.com", "Bia"));

        var again = await HandleAsync(new(userId, "bia@example.com", "Bia"));

        _ = again.Outcome.Should().Be(AccountProvisioningOutcome.AlreadyProvisioned);
    }

    [Fact]
    public async Task VeryLongName_StillGetsAnAccount()
    {
        var userId = Guid.NewGuid();

        var result = await HandleAsync(new(userId, "long@example.com", new string('x', 200)));

        _ = result.Outcome.Should().Be(AccountProvisioningOutcome.Created);
        _ = (await HasAccountAsync(userId)).Should().BeTrue();
    }

    [Fact]
    public async Task InvalidPayload_IsDeadLettered()
    {
        _ = (await HandleAsync(null)).Outcome.Should().Be(AccountProvisioningOutcome.DeadLetter);
        _ = (await HandleAsync(new(Guid.Empty, "x@example.com", "X"))).Outcome
            .Should().Be(AccountProvisioningOutcome.DeadLetter);
    }

    [Theory]
    [InlineData(null, AccountProvisioningHandler.FallbackAccountName)]
    [InlineData("  ", AccountProvisioningHandler.FallbackAccountName)]
    [InlineData(" Ana ", "Conta de Ana")]
    public void AccountName_IsAlwaysAValidName(string? userName, string expected)
        => AccountProvisioningHandler.AccountName(userName).Should().Be(expected);

    [Fact]
    public void AccountName_IsCutToTheNameLimit()
        => AccountProvisioningHandler.AccountName(new string('y', 500)).Length.Should().Be(Name.MaxLength);
}
