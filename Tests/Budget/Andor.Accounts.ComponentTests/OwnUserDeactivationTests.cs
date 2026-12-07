using System.Net;
using Andor.Accounts.Application;
using Andor.Accounts.Domain.PermissionTypes;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Deactivating the own user: refused while the person's plan pays an account other people use.</summary>
public sealed class OwnUserDeactivationTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task ThePayerOfASharedAccount_IsRefused()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        await new AccountsTestApi(_factory).AddMemberAsync(owner, accountId, PermissionType.Editor);

        var (code, _) = await ErrorAsync(await owner.PostAsync("v1/account/me/deactivate", null, TestContext.Current.CancellationToken));

        code.Should().Be(16_191);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.NoContent)]
    [InlineData(false, HttpStatusCode.BadRequest)]
    public async Task AloneInTheAccount_IdentityDecides(bool identityAccepts, HttpStatusCode expected)
    {
        var (_, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var identity = new Identity(identityAccepts);
        using var host = _factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IIdentityDeactivation>(identity)));
        using var client = host.CreateClient();
        foreach (var header in owner.DefaultRequestHeaders)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(header.Key, header.Value);
        }

        var response = await client.PostAsync("v1/account/me/deactivate", null, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(expected);
        identity.Called.Should().BeTrue();
    }

    private sealed class Identity(bool accepts) : IIdentityDeactivation
    {
        public bool Called { get; private set; }

        public Task<bool> DeactivateAsync(string bearerToken, CancellationToken cancellationToken)
        {
            Called = true;
            return Task.FromResult(accepts);
        }
    }
}
