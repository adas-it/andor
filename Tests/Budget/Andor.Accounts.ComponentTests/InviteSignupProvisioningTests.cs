using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Invites;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Service.Consumers;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// Epic #278: provisioning of a user created from an invite link accepts the invite for the new user id and, with
/// SkipPersonalAccount, creates no personal account.
/// </summary>
public sealed class InviteSignupProvisioningTests(AccountsApiFactory factory) : IClassFixture<AccountsApiFactory>
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private async Task<AccountProvisioningResult> HandleAsync(AccountProvisioningRequestedMessage message)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AccountProvisioningHandler>().HandleAsync(message, Ct);
    }

    private async Task<(Guid AccountId, HttpClient Owner, InviteOutput Invite)> InvitedAsync(string? email = null)
    {
        Guid currencyId;
        using (var scope = factory.Services.CreateScope())
        {
            currencyId = (await scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>().GetByIsoAsync("BRL", Ct))!.Id;
        }

        var owner = factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Group"));
        var created = await owner.PostAsJsonAsync("v1/Account", new AccountInput("Casa da Ana", currencyId.ToString()), ComponentTestJson.Options, Ct);
        var accountId = Guid.Parse((await created.Content.ReadFromJsonAsync<DefaultResponse<AccountOutput>>(ComponentTestJson.Options, Ct))!.Data!.Id);
        email ??= $"guest-{Guid.NewGuid():N}@example.com";
        (await owner.PostAsJsonAsync($"v1/account/{accountId}/invites", new InviteInput(email, null, PermissionType.Editor.Key),
            ComponentTestJson.Options, Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        var invite = (await (await owner.GetAsync($"v1/account/{accountId}/invites", Ct)).Content
            .ReadFromJsonAsync<DefaultResponse<ListInviteOutput>>(ComponentTestJson.Options, Ct))!.Data!.Items.Single();
        return (accountId, owner, invite);
    }

    private async Task<List<Guid>> AccountsOfAsync(Guid userId)
    {
        using var client = factory.CreateAuthenticatedClient(new TestUser(userId, "Group"));
        using var body = JsonDocument.Parse(await (await client.GetAsync("v1/Account", Ct)).Content.ReadAsStringAsync(Ct));
        return body.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
            .Select(a => Guid.Parse(a.GetProperty("id").GetString()!)).ToList();
    }

    [Fact]
    public async Task InviteSignup_JoinsTheInvitedAccount_WithoutAPersonalAccount()
    {
        var (accountId, owner, invite) = await InvitedAsync();
        using var ownerClient = owner;
        var newUser = Guid.NewGuid();

        var result = await HandleAsync(new(newUser, invite.Email!, "Bia Souza", Guid.Parse(invite.Id), SkipPersonalAccount: true));

        result.Outcome.Should().Be(AccountProvisioningOutcome.Created);
        (await AccountsOfAsync(newUser)).Should().Equal(accountId);
        var account = (await (await owner.GetAsync($"v1/Account/{accountId}", Ct)).Content
            .ReadFromJsonAsync<DefaultResponse<AccountOutput>>(ComponentTestJson.Options, Ct))!.Data!;
        account.Participants.Should().Contain(p => p.Id == newUser.ToString() && p.PermissionType.Key == PermissionType.Editor.Key);
        var after = (await (await owner.GetAsync($"v1/account/{accountId}/invites", Ct)).Content
            .ReadFromJsonAsync<DefaultResponse<ListInviteOutput>>(ComponentTestJson.Options, Ct))!.Data!.Items.Single();
        after.Status.Should().Be("accepted");
    }

    [Fact]
    public async Task InviteSignup_Redelivered_IsANoOp()
    {
        var (accountId, owner, invite) = await InvitedAsync();
        using var ownerClient = owner;
        var newUser = Guid.NewGuid();
        var message = new AccountProvisioningRequestedMessage(newUser, invite.Email!, "Bia", Guid.Parse(invite.Id), SkipPersonalAccount: true);
        _ = await HandleAsync(message);

        var again = await HandleAsync(message);

        again.Outcome.Should().Be(AccountProvisioningOutcome.Created);
        (await AccountsOfAsync(newUser)).Should().Equal(accountId);
    }

    [Fact]
    public async Task InviteWithoutSkip_GetsThePersonalAccountToo()
    {
        var (accountId, owner, invite) = await InvitedAsync();
        using var ownerClient = owner;
        var newUser = Guid.NewGuid();

        var result = await HandleAsync(new(newUser, invite.Email!, "Bia", Guid.Parse(invite.Id)));

        result.Outcome.Should().Be(AccountProvisioningOutcome.Created);
        var accounts = await AccountsOfAsync(newUser);
        accounts.Should().HaveCount(2).And.Contain(accountId);
    }

    [Fact]
    public async Task UnknownInvite_IsDeadLettered()
    {
        var result = await HandleAsync(new(Guid.NewGuid(), "x@example.com", "X", Guid.NewGuid(), SkipPersonalAccount: true));

        result.Outcome.Should().Be(AccountProvisioningOutcome.DeadLetter);
    }

    [Fact]
    public async Task CancelledInvite_IsDeadLettered()
    {
        var (accountId, owner, invite) = await InvitedAsync();
        using var ownerClient = owner;
        (await owner.DeleteAsync($"v1/account/{accountId}/invites/{invite.Id}", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        var newUser = Guid.NewGuid();

        var result = await HandleAsync(new(newUser, invite.Email!, "Bia", Guid.Parse(invite.Id), SkipPersonalAccount: true));

        result.Outcome.Should().Be(AccountProvisioningOutcome.DeadLetter);
        (await AccountsOfAsync(newUser)).Should().BeEmpty();
    }

    [Fact]
    public async Task InviteOfAnotherUser_IsDeadLettered()
    {
        var (_, owner, invite) = await InvitedAsync();
        using var ownerClient = owner;
        _ = await HandleAsync(new(Guid.NewGuid(), invite.Email!, "Bia", Guid.Parse(invite.Id), SkipPersonalAccount: true));

        var other = await HandleAsync(new(Guid.NewGuid(), invite.Email!, "Eve", Guid.Parse(invite.Id), SkipPersonalAccount: true));

        other.Outcome.Should().Be(AccountProvisioningOutcome.DeadLetter);
    }

    [Fact]
    public async Task OldMessageWithoutFlags_StillGetsOnlyThePersonalAccount()
    {
        var newUser = Guid.NewGuid();

        var message = JsonSerializer.Deserialize<AccountProvisioningRequestedMessage>(
            $$"""{"UserId":"{{newUser}}","Email":"old@example.com","Name":"Old"}""")!;
        var result = await HandleAsync(message);

        message.InviteId.Should().BeNull();
        message.SkipPersonalAccount.Should().BeFalse();
        result.Outcome.Should().Be(AccountProvisioningOutcome.Created);
        (await AccountsOfAsync(newUser)).Should().ContainSingle();
    }
}
