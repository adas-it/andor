using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Commands;
using Andor.Subscriptions.Domain.Plans;
using Andor.Subscriptions.Domain.Subscriptions;
using Andor.Subscriptions.Domain.ValueObjects;

namespace Andor.Subscriptions.Application.Commands;

/// <summary>Every command of this module carries the acting user.</summary>
public interface ISubscriptionsCommand
{
    ApplicationUser CurrentUser { get; }
}

public interface IPlanCatalogCommand : ICommands<PlanCatalogId>, ISubscriptionsCommand
{
    /// <summary>Declared once so both parent interfaces resolve to the same member.</summary>
    new ApplicationUser CurrentUser { get; }
}

public sealed record UpdatePlanCatalogCommand(
    int ExpectedVersion,
    IReadOnlyList<PlanUpdate> Updates,
    string? ActorName,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : IPlanCatalogCommand
{
    public PlanCatalogId Id { get; init; } = PlanCatalog.DefaultId;
}

/// <summary>Commands on the subscription of one billing owner; <c>Id</c> is that user's id.</summary>
public interface ISubscriptionCommand : ICommands<Guid>, ISubscriptionsCommand
{
    /// <summary>Declared once so both parent interfaces resolve to the same member.</summary>
    new ApplicationUser CurrentUser { get; }
}

public sealed record GrantSubscriptionCommand(
    Guid Id,
    string PlanCode,
    DateTime? CurrentPeriodEnd,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ISubscriptionCommand;

/// <summary>Applies the billing provider's current state of a subscription (webhook). Sent by the system, not a person.</summary>
public sealed record SyncProviderSubscriptionCommand(
    Guid Id,
    ProviderSubscriptionState State,
    string PlanCode,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ISubscriptionCommand;

/// <summary>Frees the store id of a user's ended subscription, before another user subscribes with the same store account.</summary>
public sealed record ReleaseProviderSubscriptionCommand(
    Guid Id,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ISubscriptionCommand;

public sealed record CancelSubscriptionCommand(
    Guid Id,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ISubscriptionCommand;

/// <summary>The provider announced the end of the free trial; raises the integration event through the Outbox.</summary>
public sealed record NotifyTrialWillEndCommand(
    Guid Id,
    ApplicationUser CurrentUser,
    CancellationToken CancellationToken) : ISubscriptionCommand;
