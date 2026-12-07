using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.AnnualBudgets;
using Andor.Accounts.Domain.AnnualBudgets.Repositories;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>
/// Owns the budget of one (account, year). Starts in <c>Loading</c> (stashing commands) until the saved budget, if
/// any, is read; a year never saved stays <c>null</c> until its first save. After a failed persist the state is read
/// again, so a save made elsewhere is never hidden by a stale in-memory version.
/// </summary>
public class AnnualBudgetActor : ReceiveActor, IWithUnboundedStash
{
    private readonly AccountId _accountId;
    private readonly int _year;
    private readonly IServiceProvider _serviceProvider;
    private AnnualBudget? _budget;

    public IStash? Stash { get; set; }

    public AnnualBudgetActor(AccountId accountId, int year, IServiceProvider serviceProvider)
    {
        _accountId = accountId;
        _year = year;
        _serviceProvider = serviceProvider;

        Become(Loading);
    }

    protected override void PreStart()
    {
        Self.Tell(new PreLoadAnnualBudget());
        base.PreStart();
    }

    private void Loading()
    {
        ReceiveAsync<PreLoadAnnualBudget>(async _ =>
        {
            await ReloadAsync();
            Become(Ready);
            Stash!.UnstashAll();
        });

        ReceiveAny(_ => Stash!.Stash());
    }

    private void Ready()
    {
        ReceiveAsync<SaveAnnualBudgetCommand>(HandleSaveAsync);
    }

    private async Task ReloadAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        _budget = await scope.ServiceProvider.GetRequiredService<ICommandsAnnualBudgetRepository>()
            .GetAsync(_accountId, _year, CancellationToken.None);
    }

    private async Task HandleSaveAsync(SaveAnnualBudgetCommand cmd)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var accounts = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            var budgets = scope.ServiceProvider.GetRequiredService<ICommandsAnnualBudgetRepository>();

            var account = await accounts.GetByIdAsync(_accountId, cmd.CancellationToken);
            if (account == null)
            {
                Reply(Failure(nameof(cmd.AccountId), "Account not found.", AccountErrorCode.UserNotMember), null);
                return;
            }

            var budget = _budget;
            if (budget == null)
            {
                var (created, newBudget) = AnnualBudget.New(_accountId, _year, account.StartYear?.Value, DateTime.UtcNow.Year);
                if (created.IsFailure)
                {
                    Reply(created, null);
                    return;
                }

                budget = newBudget!;
            }

            budget.ResetNotifications();

            var usable = account.SubCategories
                .Where(x => x.SubCategory is { IsDeleted: false })
                .Select(x => x.SubCategoryId)
                .ToHashSet();

            var result = budget.Replace(cmd.ExpectedVersion, cmd.Lines, usable, cmd.CurrentUser.UserId);
            if (result.IsFailure)
            {
                Reply(result, null);
                return;
            }

            if (!await budgets.PersistAsync(budget, cmd.CancellationToken))
            {
                // Saved elsewhere in between: the database wins.
                await ReloadAsync();
                Reply(Failure(nameof(AnnualBudget.Version), "The budget was saved by someone else.",
                    AccountErrorCode.AnnualBudgetVersionConflict), null);
                return;
            }

            _budget = budget;
            Reply(result, budget);
        }
        catch (Exception ex)
        {
            await ReloadAsync();
            Sender.Tell(new Status.Failure(ex));
        }
    }

    private void Reply(DomainResult result, AnnualBudget? budget) => Sender.Tell((result, budget));

    private static DomainResult Failure(string field, string message, DomainErrorCode code)
        => DomainResult.Failure(errors: [new Notification(field, message, code)]);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Sonar", "S2094",
        Justification = "Actor message without data.")]
    private sealed record PreLoadAnnualBudget;
}
