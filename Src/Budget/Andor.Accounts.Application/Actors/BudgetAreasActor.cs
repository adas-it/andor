using Akka.Actor;
using Andor.Accounts.Application.Commands.Contracts;
using Andor.Accounts.Domain.Accounts.Errors;
using Andor.Accounts.Domain.Accounts.Repositories;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.BudgetAreas;
using Andor.Accounts.Domain.BudgetAreas.Repositories;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.SubCategories.ValueObjects;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Application.Actors;

/// <summary>
/// Owns the budget areas of one account. Starts in <c>Loading</c> (stashing commands) until the saved areas, if any, are
/// read; <c>null</c> = the default areas. After a failed persist the state is read again.
/// </summary>
public class BudgetAreasActor : ReceiveActor, IWithUnboundedStash
{
    private readonly AccountId _accountId;
    private readonly IServiceProvider _serviceProvider;
    private BudgetAreaPlan? _plan;

    public IStash? Stash { get; set; }

    public BudgetAreasActor(AccountId accountId, IServiceProvider serviceProvider)
    {
        _accountId = accountId;
        _serviceProvider = serviceProvider;

        Become(Loading);
    }

    protected override void PreStart()
    {
        Self.Tell(new PreLoadBudgetAreas());
        base.PreStart();
    }

    private void Loading()
    {
        ReceiveAsync<PreLoadBudgetAreas>(async _ =>
        {
            await ReloadAsync();
            Become(Ready);
            Stash!.UnstashAll();
        });

        ReceiveAny(_ => Stash!.Stash());
    }

    private void Ready()
    {
        ReceiveAsync<SaveBudgetAreasCommand>(HandleSaveAsync);
        ReceiveAsync<ResetBudgetAreasCommand>(HandleResetAsync);
    }

    private async Task ReloadAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        _plan = await scope.ServiceProvider.GetRequiredService<ICommandsBudgetAreaRepository>()
            .GetAsync(_accountId, CancellationToken.None);
    }

    private async Task HandleSaveAsync(SaveBudgetAreasCommand cmd)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var accounts = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            var areas = scope.ServiceProvider.GetRequiredService<ICommandsBudgetAreaRepository>();

            var account = await accounts.GetByIdAsync(_accountId, cmd.CancellationToken);
            if (account == null || account.Members.All(m => m.UserId != cmd.CurrentUser.UserId))
            {
                Reply(Failure(nameof(cmd.AccountId), "Account not found.", AccountErrorCode.UserNotMember), null);
                return;
            }

            var spending = Spending(account);
            var current = _plan ?? BudgetAreaPlan.Default(_accountId, spending);
            var (result, plan) = BudgetAreaPlan.Replace(_accountId, cmd.Areas, spending.Select(x => x.Id).ToHashSet(), current,
                cmd.Deductions);
            if (result.IsFailure)
            {
                Reply(result, null);
                return;
            }

            await areas.ReplaceAsync(_accountId, plan, cmd.CancellationToken);
            _plan = plan;
            Reply(result, plan);
        }
        catch (Exception ex)
        {
            await ReloadAsync();
            Sender.Tell(new Status.Failure(ex));
        }
    }

    private async Task HandleResetAsync(ResetBudgetAreasCommand cmd)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var accounts = scope.ServiceProvider.GetRequiredService<ICommandsAccountRepository>();
            var account = await accounts.GetByIdAsync(_accountId, cmd.CancellationToken);
            if (account == null || account.Members.All(m => m.UserId != cmd.CurrentUser.UserId))
            {
                Reply(Failure(nameof(cmd.AccountId), "Account not found.", AccountErrorCode.UserNotMember), null);
                return;
            }

            await scope.ServiceProvider.GetRequiredService<ICommandsBudgetAreaRepository>()
                .ReplaceAsync(_accountId, null, cmd.CancellationToken);
            _plan = null;
            Reply(DomainResult.Success(), BudgetAreaPlan.Default(_accountId, Spending(account)));
        }
        catch (Exception ex)
        {
            await ReloadAsync();
            Sender.Tell(new Status.Failure(ex));
        }
    }

    /// <summary>The spending subcategories of the account (not deleted), the only ones an area can hold.</summary>
    internal static List<(SubCategoryId Id, Guid CategoryId)> Spending(Domain.Accounts.Account account)
        => [.. account.SubCategories
            .Where(x => x.SubCategory is { IsDeleted: false, Category: not null } s && s.Type == MovementType.MoneySpending)
            .Select(x => (x.SubCategoryId, x.RequiredSubCategory.CategoryId.Value))];

    private void Reply(DomainResult result, BudgetAreaPlan? plan) => Sender.Tell((result, plan));

    private static DomainResult Failure(string field, string message, DomainErrorCode code)
        => DomainResult.Failure(errors: [new Notification(field, message, code)]);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Sonar", "S2094",
        Justification = "Actor message without data.")]
    private sealed record PreLoadBudgetAreas;
}
