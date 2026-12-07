using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.Users;
using Andor.Authorizations.Domain.Entitlements;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>Cancel and resend invite, change role, remove member and leave (spec configuracoes-conta, Epic #278).</summary>
public partial class AccountActor
{
    /// <summary>The application clock (TimeProvider), so invite validity can be tested.</summary>
    private DateTime UtcNow() => _serviceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;

    private void ReadyMembers()
    {
        ReceiveAsync<CancelInviteCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.CancelInvite(cmd.InviteId, cmd.CurrentUser.UserId))));

        ReceiveAsync<ResendInviteCommand>(cmd => RunAsync(cmd.CancellationToken, async _ =>
        {
            using var limitScope = _serviceProvider.CreateScope();
            var memberLimit = await LimitAsync(limitScope.ServiceProvider, _account!.BillingOwnerUserId,
                EntitlementCatalog.Limits.MembersMax, cmd.CancellationToken);
            return _account.ResendInvite(cmd.InviteId, cmd.CurrentUser.UserId, memberLimit, cmd.Notice, UtcNow(), cmd.TokenIssued);
        }));

        ReceiveAsync<AcceptInviteOnSignupCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.AcceptInviteOnSignup(cmd.InviteId, cmd.NewUserId))));

        ReceiveAsync<ChangeMemberRoleCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.ChangeMemberRole(cmd.MemberUserId, cmd.Role, cmd.CurrentUser.UserId))));

        ReceiveAsync<RemoveMemberCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.RemoveMember(new User { Id = cmd.MemberUserId }, cmd.CurrentUser.UserId))));

        ReceiveAsync<LeaveAccountCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.Leave(cmd.CurrentUser.UserId))));

        ReceiveAsync<DeleteAccountCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.SoftDelete(cmd.CurrentUser.UserId))));

        ReceiveAsync<RequestUpgradeCommand>(cmd => RunAsync(cmd.CancellationToken, repo =>
        {
            var result = _account!.RequestUpgrade(cmd.Request, cmd.RequesterName, cmd.Request.Reason);
            if (result.IsSuccess)
            {
                repo.AddUpgradeRequest(cmd.Request);
            }

            return Task.FromResult(result);
        }));
    }
}
