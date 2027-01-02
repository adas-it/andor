using Akka.Actor;
using Andor.Authorizations.Application;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Subscriptions.Application.Commands;
using Andor.Subscriptions.Domain.Errors;
using Andor.Subscriptions.Domain.Repositories;
using Andor.Subscriptions.Domain.Subscriptions;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Subscriptions.Application.Actors;

/// <summary>Reply of every subscriptions actor: the domain outcome and the changed aggregate (null on failure).</summary>
public sealed record ActorReply(DomainResult Result, object? Aggregate);

/// <summary>
/// Base for the actors of this module: each command runs in a fresh DI scope with the caller as current user, one at a
/// time per aggregate (Akka mailbox), and always replies (a crash becomes <see cref="Status.Failure"/>).
/// </summary>
public abstract class ScopedCommandActor : ReceiveActor
{
    private readonly IServiceProvider _serviceProvider;

    protected ScopedCommandActor(IServiceProvider serviceProvider) => _serviceProvider = serviceProvider;

    protected void Handle<TCommand>(Func<TCommand, IServiceProvider, Task<ActorReply>> handler)
        where TCommand : class, ISubscriptionsCommand
    {
        ReceiveAsync<TCommand>(async command =>
        {
            var sender = Sender;
            using var scope = _serviceProvider.CreateScope();
            var userContext = scope.ServiceProvider.GetRequiredService<IUserContextAccessor>();
            userContext.CurrentUser = command.CurrentUser;

            try
            {
                sender.Tell(await handler(command, scope.ServiceProvider));
            }
            catch (ConcurrencyConflictException)
            {
                sender.Tell(Fail("version", "The data was changed by another request. Reload and try again.",
                    SubscriptionsErrorCodes.CatalogVersionConflict));
            }
            catch (Exception ex)
            {
                sender.Tell(new Status.Failure(ex));
            }
            finally
            {
                userContext.CurrentUser = null;
            }
        });
    }

    protected static ActorReply Fail(string field, string message, Andor.Domain.Common.ValuesObjects.DomainErrorCode code)
        => new(DomainResult.Failure(errors: [new Notification(field, message, code)]), null);
}

/// <summary>Serializes every change of the plan catalog.</summary>
public sealed class PlanCatalogActor : ScopedCommandActor
{
    public PlanCatalogActor(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        Handle<UpdatePlanCatalogCommand>(async (command, services) =>
        {
            var repository = services.GetRequiredService<IPlanCatalogRepository>();
            var clock = services.GetRequiredService<TimeProvider>();
            var catalog = await repository.GetForUpdateAsync(command.CancellationToken);
            if (catalog is null)
            {
                return Fail("catalog", "The plan catalog is not initialized.", SubscriptionsErrorCodes.CatalogNotFound);
            }

            var (result, changes) = catalog.Update(command.ExpectedVersion, command.Updates, command.CurrentUser.UserId,
                command.ActorName, clock.GetUtcNow().UtcDateTime);

            if (result.IsSuccess && changes.Count > 0)
            {
                await repository.PersistAsync(catalog, command.CancellationToken);
            }

            return new ActorReply(result, result.IsSuccess ? catalog : null);
        });
    }
}

/// <summary>Serializes every change of one billing owner's subscription.</summary>
public sealed class SubscriptionActor : ScopedCommandActor
{
    public SubscriptionActor(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        Handle<GrantSubscriptionCommand>(async (command, services) =>
        {
            var catalog = await services.GetRequiredService<IPlanCatalogRepository>().GetAsync(command.CancellationToken);
            var plan = catalog?.Find(command.PlanCode);
            if (plan is null)
            {
                return Fail("planCode", $"Plan '{command.PlanCode}' does not exist.", SubscriptionsErrorCodes.PlanNotFound);
            }

            var repository = services.GetRequiredService<ISubscriptionRepository>();
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            var subscription = await repository.GetByUserForUpdateAsync(command.Id, command.CancellationToken);

            DomainResult result;
            if (subscription is null)
            {
                (result, subscription) = Subscription.GrantManually(command.Id, plan, command.CurrentPeriodEnd,
                    command.CurrentUser.UserId, now);
            }
            else
            {
                result = subscription.ChangeManually(plan, command.CurrentPeriodEnd, command.CurrentUser.UserId, now);
            }

            if (result.IsSuccess)
            {
                await repository.PersistAsync(subscription!, command.CancellationToken);
            }

            return new ActorReply(result, result.IsSuccess ? subscription : null);
        });

        Handle<SyncProviderSubscriptionCommand>(async (command, services) =>
        {
            var repository = services.GetRequiredService<ISubscriptionRepository>();
            var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            var subscription = await repository.GetByUserForUpdateAsync(command.Id, command.CancellationToken);

            if (subscription is null)
            {
                DomainResult started;
                (started, subscription) = Subscription.StartFromProvider(command.Id, command.State, command.PlanCode, now);
                if (started.IsFailure)
                {
                    return new ActorReply(started, null);
                }
            }
            else if (!subscription.SyncFromProvider(command.State, command.PlanCode, now))
            {
                return new ActorReply(DomainResult.Success(), subscription);
            }

            await repository.PersistAsync(subscription!, command.CancellationToken);
            return new ActorReply(DomainResult.Success(), subscription);
        });

        Handle<NotifyTrialWillEndCommand>(async (command, services) =>
        {
            var repository = services.GetRequiredService<ISubscriptionRepository>();
            var subscription = await repository.GetByUserForUpdateAsync(command.Id, command.CancellationToken);
            if (subscription is null)
            {
                return Fail("userId", "This user has no subscription.", SubscriptionsErrorCodes.SubscriptionNotFound);
            }

            var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            var result = subscription.NotifyTrialWillEnd(now);
            if (result.IsSuccess)
            {
                await repository.PersistAsync(subscription, command.CancellationToken);
            }

            return new ActorReply(result, subscription);
        });

        Handle<ReleaseProviderSubscriptionCommand>(async (command, services) =>
        {
            var repository = services.GetRequiredService<ISubscriptionRepository>();
            var subscription = await repository.GetByUserForUpdateAsync(command.Id, command.CancellationToken);
            if (subscription is null)
            {
                return new ActorReply(DomainResult.Success(), null);
            }

            var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            var result = subscription.ReleaseProviderSubscription(now);
            if (result.IsSuccess)
            {
                await repository.PersistAsync(subscription, command.CancellationToken);
            }

            return new ActorReply(result, subscription);
        });

        Handle<CancelSubscriptionCommand>(async (command, services) =>
        {
            var repository = services.GetRequiredService<ISubscriptionRepository>();
            var subscription = await repository.GetByUserForUpdateAsync(command.Id, command.CancellationToken);
            if (subscription is null)
            {
                return Fail("userId", "This user has no subscription.", SubscriptionsErrorCodes.SubscriptionNotFound);
            }

            var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            var result = subscription.Cancel(command.CurrentUser.UserId, now);
            if (result.IsSuccess)
            {
                await repository.PersistAsync(subscription, command.CancellationToken);
            }

            return new ActorReply(result, subscription);
        });
    }
}

/// <summary>Routes catalog commands to the single catalog actor.</summary>
public sealed class PlanCatalogManagerActor : ReceiveActor
{
    public PlanCatalogManagerActor(IServiceProvider serviceProvider)
    {
        Receive<IPlanCatalogCommand>(command =>
        {
            var name = $"{nameof(PlanCatalogActor)}-{command.Id}";
            var child = Context.Child(name);
            if (child.Equals(ActorRefs.Nobody))
            {
                child = Context.ActorOf(Props.Create(() => new PlanCatalogActor(serviceProvider)), name);
            }

            child.Forward(command);
        });
    }
}

/// <summary>Routes subscription commands to one actor per billing owner.</summary>
public sealed class SubscriptionManagerActor : ReceiveActor
{
    public SubscriptionManagerActor(IServiceProvider serviceProvider)
    {
        Receive<ISubscriptionCommand>(command =>
        {
            var name = $"{nameof(SubscriptionActor)}-{command.Id}";
            var child = Context.Child(name);
            if (child.Equals(ActorRefs.Nobody))
            {
                child = Context.ActorOf(Props.Create(() => new SubscriptionActor(serviceProvider)), name);
            }

            child.Forward(command);
        });
    }
}
