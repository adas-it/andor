using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.Users;

namespace Andor.Accounts.Application.Actors;

/// <summary>Cancel invite, change role, remove member and leave (spec configuracoes-conta).</summary>
public partial class AccountActor
{
    private void ReadyMembers()
    {
        ReceiveAsync<CancelInviteCommand>(cmd => RunAsync(cmd.CancellationToken, _ =>
            Task.FromResult(_account!.CancelInvite(cmd.InviteId, cmd.CurrentUser.UserId))));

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
