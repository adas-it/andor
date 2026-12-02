using Akka.Actor;
using Akka.Hosting;
using Andor.Accounts.Application.Actors;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Members;
using Andor.Authorizations.Domain;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Entitlements;

public sealed record UpgradeRequestOutput(bool AlreadyRequested);

public interface IUpgradeRequestService
{
    Task<ApplicationResult<UpgradeRequestOutput?>> RequestAsync(Guid accountId, string? reason, string? planCode, ApplicationUser user,
        CancellationToken cancellationToken);
}

/// <summary>"Pedir para {responsável}": antiflood of 7 days per member and reason; the billing owner cannot ask themselves.</summary>
public sealed class UpgradeRequestService(
    ActorRegistry registry,
    ICommandsAccountRepository repository,
    IMemberPermissions members,
    IMemberProfileRepository profiles,
    TimeProvider clock) : IUpgradeRequestService
{
    private readonly IActorRef _accounts = registry.Get<AccountManagerActor>();

    public async Task<ApplicationResult<UpgradeRequestOutput?>> RequestAsync(Guid accountId, string? reason, string? planCode, ApplicationUser user,
        CancellationToken cancellationToken)
    {
        reason = reason?.ToLowerInvariant() ?? "other";
        if (!UpgradeRequest.Reasons.Contains(reason))
        {
            reason = "other";
        }

        var access = await members.AccessAsync(accountId, user.UserId, cancellationToken);
        if (access is null)
        {
            return ApplicationResult<UpgradeRequestOutput?>.Failure([AccountErrors.AccountNotFound()]);
        }

        if (access.BillingOwnerId == user.UserId)
        {
            return ApplicationResult<UpgradeRequestOutput?>.Failure([AccountErrors.UpgradeRequestBySelf()]);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var last = await repository.LastUpgradeRequestAsync(AccountId.Load(accountId), user.UserId, reason, cancellationToken);
        if (last is not null && now - last.CreatedAt < UpgradeRequest.Antiflood)
        {
            return ApplicationResult<UpgradeRequestOutput?>.Success(Data: new UpgradeRequestOutput(true));
        }

        var name = (await profiles.GetManyAsync([user.UserId], cancellationToken)).GetValueOrDefault(user.UserId)?.Name ?? MemberProfile.Unknown;
        var request = UpgradeRequest.New(accountId, user.UserId, access.BillingOwnerId, reason, planCode, now);
        var (result, _) = await _accounts.Ask<(DomainResult, Account?)>(
            new RequestUpgradeCommand(AccountId.Load(accountId), request, name, user, cancellationToken), cancellationToken);
        if (result.IsFailure)
        {
            var response = ApplicationResult<UpgradeRequestOutput?>.Success();
            await HandleAccountResult.HandleResultAccount(result, response);
            return response;
        }

        return ApplicationResult<UpgradeRequestOutput?>.Success(Data: new UpgradeRequestOutput(false));
    }
}
