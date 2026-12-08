using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Application.Commands.Interfaces;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Authorizations.Domain;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// A message about an account that does not exist must not be waited on forever: the consumer takes one at a time, so a
/// single unanswered command stops its whole subscription.
/// </summary>
public sealed class MissingAccountCommandTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task SeedingAnAccountThatDoesNotExist_FailsInsteadOfWaiting_EveryTime()
    {
        using var scope = _factory.Services.CreateScope();
        var commands = scope.ServiceProvider.GetRequiredService<IAccountCommandsService>();
        var id = AccountId.Load(Guid.NewGuid());
        var user = new ApplicationUser(Guid.NewGuid(), "User", true, "TenantA");

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var seed = () => commands.SeedAccountDefaultsAsync(new SeedAccountDefaultsCommand(id, user, TestContext.Current.CancellationToken))
                .WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

            await seed.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not found*");
        }
    }
}
