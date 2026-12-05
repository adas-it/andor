using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Invites.ValueObjects;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;

namespace Andor.Accounts.Application.Commands.Contracts;

/// <summary>Spec configuracoes-conta: member operations of the account settings modal (BACKEND-PENDINGS §10/§11).</summary>
public record CancelInviteCommand(AccountId Id, InviteId InviteId, ApplicationUser CurrentUser, CancellationToken CancellationToken)
    : ICommands<AccountId>;

public record ChangeMemberRoleCommand(AccountId Id, Guid MemberUserId, PermissionType Role, ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ICommands<AccountId>;

public record RemoveMemberCommand(AccountId Id, Guid MemberUserId, ApplicationUser CurrentUser, CancellationToken CancellationToken)
    : ICommands<AccountId>;

public record LeaveAccountCommand(AccountId Id, ApplicationUser CurrentUser, CancellationToken CancellationToken) : ICommands<AccountId>;

/// <summary>Soft-deletes the account; the global soft-delete filter then hides it from every query and denies access.</summary>
public record DeleteAccountCommand(AccountId Id, ApplicationUser CurrentUser, CancellationToken CancellationToken) : ICommands<AccountId>;

/// <summary>Spec avisos-limite §2: the request row and the notice to the billing owner go in one save.</summary>
public record RequestUpgradeCommand(AccountId Id, Andor.Accounts.Domain.Accounts.UpgradeRequest Request, string RequesterName,
    ApplicationUser CurrentUser, CancellationToken CancellationToken) : ICommands<AccountId>;
