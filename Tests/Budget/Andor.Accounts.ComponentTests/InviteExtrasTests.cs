using System.Net;
using System.Net.Http.Json;
using Andor.Accounts.Contracts.Invites;
using Andor.Accounts.Domain.Members;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Copy link (#56), personal message (#57) and the e-mail of an existing member (#65).</summary>
public sealed class InviteExtrasTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> InviteAsync(HttpClient owner, Guid accountId, string email, string? message = null)
        => owner.PostAsJsonAsync($"v1/account/{accountId}/invites",
            new InviteInput(email, null, PermissionType.Editor.Key, message), ComponentTestJson.Options, Ct);

    [Fact]
    public async Task TheLinkOfAPendingInvite_CanBeCopied()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        (await InviteAsync(owner, accountId, "friend@example.test", "See you there")).EnsureSuccessStatusCode();
        var list = await owner.GetStringAsync($"v1/account/{accountId}/invites", Ct);
        var inviteId = System.Text.Json.JsonDocument.Parse(list).RootElement.GetProperty("data").GetProperty("items")[0]
            .GetProperty("id").GetString();

        var response = await owner.PostAsync($"v1/account/{accountId}/invites/{inviteId}/link", null, Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("?token=");
        var unknown = await owner.PostAsync($"v1/account/{accountId}/invites/{Guid.NewGuid()}/link", null, Ct);
        unknown.StatusCode.Should().NotBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AMessageThatIsTooLong_IsRefused()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();

        var response = await InviteAsync(owner, accountId, "friend@example.test", new string('a', 301));

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task TheEmailOfAMember_CannotBeInvited()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var (_, member) = await Api.AddMemberAsync(owner, accountId, PermissionType.Editor);
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IMemberProfileRepository>()
                .SetEmailAsync(member.Id, "Member@Example.test", Ct);
        }

        var (code, _) = await ErrorAsync(await InviteAsync(owner, accountId, "member@example.test"));

        code.Should().Be(16_105);
    }
}
