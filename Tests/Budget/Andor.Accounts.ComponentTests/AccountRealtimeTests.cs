using System.Net.Http.Json;
using System.Threading.Channels;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.RestApi;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// Real time of the account (AccountHub): a member joined to the account hears about a change made by another member
/// as soon as it is saved, and a stranger cannot join.
/// </summary>
public sealed class AccountRealtimeTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed record Changed(Guid AccountId, List<string> Kinds, Guid? ByUserId);

    private HubConnection Connect(TestUser user)
        => new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, AccountHub.Path.TrimStart('/')), options =>
            {
                // TestServer speaks plain HTTP only: long polling, the test user in the headers like the REST clients.
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Headers[TestAuthHeaders.UserId] = user.Id.ToString();
                options.Headers[TestAuthHeaders.Group] = user.Group;
                options.Headers[TestAuthHeaders.Tenant] = user.Tenant;
            })
            .Build();

    [Fact]
    public async Task MovementSavedByOneMember_ReachesTheOtherMember_Immediately()
    {
        var (accountId, owner, ownerUser) = await Api.CreateBudgetAsync();
        var (_, viewerUser) = await Api.AddMemberAsync(owner, accountId, PermissionType.Viewer);

        var category = await CreateCategoryAsync(owner, accountId, "Casa");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Luz");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito", Kind = 2 });

        await using var viewer = Connect(viewerUser);
        var received = Channel.CreateUnbounded<Changed>();
        viewer.On<Guid, List<string>, Guid?>(AccountHub.ChangedEvent,
            (account, kinds, by) => received.Writer.TryWrite(new Changed(account, kinds, by)));
        await viewer.StartAsync(TestContext.Current.CancellationToken);
        (await viewer.InvokeAsync<bool>(nameof(AccountHub.JoinAccount), accountId, TestContext.Current.CancellationToken)).Should().BeTrue();

        var input = new RegisterFinancialMovementInput
        {
            Date = DateTime.UtcNow, Name = "Conta de luz", Value = 120, SubCategoryId = Guid.Parse(sub.Id),
            PaymentMethodId = Guid.Parse(debit.Id), StatusId = 1,
        };
        (await owner.PostAsJsonAsync($"v1/account/{accountId}/financial-movement", input, ComponentTestJson.Options, TestContext.Current.CancellationToken))
            .EnsureSuccessStatusCode();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Changed change;
        do
        {
            change = await received.Reader.ReadAsync(timeout.Token);
        }
        while (!change.Kinds.Contains("movements"));

        change.AccountId.Should().Be(accountId);
        change.ByUserId.Should().Be(ownerUser.Id);
    }

    [Fact]
    public async Task Stranger_CannotJoinTheAccount()
    {
        var (accountId, _, _) = await Api.CreateBudgetAsync();

        await using var stranger = Connect(new TestUser(Guid.NewGuid(), "Users"));
        await stranger.StartAsync(TestContext.Current.CancellationToken);

        (await stranger.InvokeAsync<bool>(nameof(AccountHub.JoinAccount), accountId, TestContext.Current.CancellationToken)).Should().BeFalse();
    }
}
