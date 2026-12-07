using System.Globalization;
using Andor.Accounts.Application.Interfaces;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Invites.Responses;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.CashFlows.Repositories;
using Andor.Accounts.Domain.FinancialMovements.Repositories;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Authorizations.Domain;
using Andor.Foundation.Application.Queries;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Accounts.Application.Queries;

public class AccountQueriesService(IAccountQueriesRepository accountQueriesRepository,
    ICurrentUserService currentUser,
    ICommandsCashFlowRepository commandsCashFlowRepository,
    IFinancialMovementQueriesRepository financialMovementQueriesRepository,
    Andor.Accounts.Domain.Members.IMemberProfileRepository profiles,
    TimeProvider clock) : IAccountQueriesService
{
    /// <summary>Names and initials of the members, from the profile read model.</summary>
    private async Task NameMembersAsync(IEnumerable<AccountOutput> accounts, CancellationToken cancellationToken)
    {
        var list = accounts.ToList();
        var ids = list.SelectMany(a => a.Participants ?? []).Select(p => Guid.TryParse(p.Id, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty).Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var names = await profiles.GetManyAsync(ids, cancellationToken);
        foreach (var participant in list.SelectMany(a => a.Participants ?? []))
        {
            if (Guid.TryParse(participant.Id, out var id) && names.TryGetValue(id, out var profile))
            {
                participant.Name = profile.Name;
                participant.Initials = profile.Initials;
                participant.Email = profile.Email;
            }
        }
    }

    private readonly IAccountQueriesRepository _accountQueriesRepository = accountQueriesRepository;
    private readonly ICurrentUserService _currentUser = currentUser;
    private readonly ICommandsCashFlowRepository _commandsCashFlowRepository = commandsCashFlowRepository;
    private readonly IFinancialMovementQueriesRepository _financialMovementQueriesRepository = financialMovementQueriesRepository;

    public async Task<ApplicationResult<AccountOutput?>> GetByIdAsync(AccountId id, CancellationToken cancellationToken)
    {
        var UserId = _currentUser.GetCurrentUser().UserId;

        var result = await _accountQueriesRepository.GetPartialForMemberAsync(id, UserId,
            AccountParts.Currency | AccountParts.Members | AccountParts.Invites, cancellationToken);

        if (result is null)
        {
            return ApplicationResult<AccountOutput?>.Failure();
        }

        var ranges = await _accountQueriesRepository.GetMovementDateRangesAsync([id], cancellationToken);
        var range = ranges.GetValueOrDefault(id);

        var resultAccount = result.ToAccountOutput(UserId)!;
        await NameMembersAsync([resultAccount], cancellationToken);

        resultAccount.FirstMovement = range?.First;
        resultAccount.LastMovement = range?.Last;

        return ApplicationResult<AccountOutput?>.Success(Data: resultAccount);
    }

    public async Task<ApplicationResult<ListInviteOutput>> GetInvitesAsync(AccountId id, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetCurrentUser().UserId;

        var result = await _accountQueriesRepository.GetPartialForMemberAsync(id, userId, AccountParts.Invites, cancellationToken);

        if (result is null)
        {
            return ApplicationResult<ListInviteOutput>.Failure();
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var invites = result.Invites.Select(x => x.ToInviteOutput(now)!).ToList();

        return ApplicationResult<ListInviteOutput>.Success(Data: new ListInviteOutput(invites));
    }

    public async Task<ApplicationResult<ListAccountOutput>> GetListAsync(SearchInput input, CancellationToken cancellationToken)
    {
        var UserId = _currentUser.GetCurrentUser().UserId;

        var result = await _accountQueriesRepository.SearchAsync(input, cancellationToken);

        var resultAccount = new ListAccountOutput(result.CurrentPage, result.PerPage, result.Total,
            result.Items.Where(x => x.Members.Any(m => m.UserId == UserId)).Select(x => x.ToAccountOutput(UserId)!).ToList());
        await NameMembersAsync(resultAccount.Items, cancellationToken);

        var ranges = await _accountQueriesRepository.GetMovementDateRangesAsync(
            [.. resultAccount.Items.Select(x => AccountId.Load(x.Id))], cancellationToken);
        foreach (var item in resultAccount.Items)
        {
            var range = ranges.GetValueOrDefault(AccountId.Load(item.Id));
            item.LastMovement = range?.Last;
            item.FirstMovement = range?.First;
        }

        return ApplicationResult<ListAccountOutput>.Success(Data: resultAccount);
    }

    public async Task<ApplicationResult<CashFlowOutput>> GetCashFlowAsync(AccountId accountId, Month month, Year year, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetCurrentUser().UserId;

        if (!await _accountQueriesRepository.IsMemberOfAccountAsync(accountId, userId, cancellationToken))
        {
            return ApplicationResult<CashFlowOutput>.Failure();
        }

        var period = (year * 100) + month;

        var current = await _commandsCashFlowRepository.GetByAccountAndPeriodAsync(accountId, period, cancellationToken);

        if (current is not null)
        {
            return ApplicationResult<CashFlowOutput>.Success(Data: new CashFlowOutput()
            {
                Id = current.Id,
                Month = current.Month,
                Year = current.Year,
                MonthRevenues = current.MonthRevenues,
                FinalBalancePreviousMonth = current.FinalBalancePreviousMonth,
                ForecastUpcomingRevenues = current.ForecastUpcomingRevenues,
                RevenuesBalance = current.RevenuesBalance,
                Expenses = current.Expenses,
                AccountBalance = current.AccountBalance,
                ForecastExpenses = current.ForecastExpenses,
                BalanceForecast = current.BalanceForecast,
                MonthlyDeficitSurplus = current.MonthlyDeficitSurplus,
                Transfers = current.Transfers,
            });

        }

        var lastOne = await _commandsCashFlowRepository.GetLatestBeforeAsync(accountId, period, cancellationToken);

        if (lastOne is not null)
        {
            return await Task.FromResult(ApplicationResult<CashFlowOutput>.Success(Data: new CashFlowOutput()
            {
                Id = Guid.NewGuid(),
                Month = month,
                Year = year,
                MonthRevenues = 0,
                FinalBalancePreviousMonth = lastOne.AccountBalance,
                ForecastUpcomingRevenues = 0,
                RevenuesBalance = 0,
                Expenses = 0,
                AccountBalance = 0,
                ForecastExpenses = 0,
                BalanceForecast = 0,
                MonthlyDeficitSurplus = 0
            }));
        }

        return await Task.FromResult(ApplicationResult<CashFlowOutput>.Success(Data: new CashFlowOutput()
        {
            Id = Guid.NewGuid(),
            Month = month,
            Year = year,
            MonthRevenues = 0,
            FinalBalancePreviousMonth = 0,
            ForecastUpcomingRevenues = 0,
            RevenuesBalance = 0,
            Expenses = 0,
            AccountBalance = 0,
            ForecastExpenses = 0,
            BalanceForecast = 0,
            MonthlyDeficitSurplus = 0
        }));

    }

    public async Task<ApplicationResult<List<FinancialSummariesOutput>>> GetFinancialSummaryAsync(AccountId accountId, Month month, Year year, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetCurrentUser().UserId;

        if (!await _accountQueriesRepository.IsMemberOfAccountAsync(accountId, userId, cancellationToken))
        {
            return ApplicationResult<List<FinancialSummariesOutput>>.Failure();
        }

        var response = ApplicationResult<List<FinancialSummariesOutput>>.Success();

        var listFinancialMovements = await _financialMovementQueriesRepository.GetAllFinancialMovementsByMonth(
            accountId,
            month,
            year,
            cancellationToken);

        // By line for split movements; invoice payments are left out (their purchases already count).
        var it = listFinancialMovements.Where(x => x.Status.Key == MovementStatus.Accomplished.Key)
            .SelectMany(x => x.CategoryParts().Select(part => new
            {
                Category = new FinancialSummariesOutput.SummariesOutput(part.SubCategory.RequiredCategory.Id.ToString(), part.SubCategory.RequiredCategory.Name.Value ?? string.Empty, 0),
                SubCategory = new FinancialSummariesOutput.SummariesOutput(part.SubCategory.Id.ToString(), part.SubCategory.Name.Value ?? string.Empty, 0),
                CategoryType = new KeyValuePair<int, string>(part.SubCategory.RequiredCategory.Type.Key, part.SubCategory.RequiredCategory.Type.Name),
                Week = GetWeekOfMonth(x.Date),
                part.Value
            })).ToList();

        var items = it.GroupBy(x => new { x.Category, x.SubCategory, x.CategoryType })
            .Select(x => new FinancialSummariesOutput()
            {
                Category = x.Key.Category,
                SubCategory = x.Key.SubCategory,
                CategoryType = new KeyValuePair<int, string>(x.Key.CategoryType.Key, x.Key.CategoryType.Value),
                Week1 = x.Where(z => z.Week == 1).Sum(z => z.Value),
                Week2 = x.Where(z => z.Week == 2).Sum(z => z.Value),
                Week3 = x.Where(z => z.Week == 3).Sum(z => z.Value),
                Week4 = x.Where(z => z.Week == 4).Sum(z => z.Value),
                Week5 = x.Where(z => z.Week == 5).Sum(z => z.Value)
            });

        var output = items
            .OrderBy(x => x.CategoryType.Key).ToList();

        _ = response.SetData(output);

        return response;
    }

    public async Task<ApplicationResult<List<CategorySummariesOutput>>> GetCategorySummaryAsync(AccountId accountId, Month month, Year year, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetCurrentUser().UserId;

        if (!await _accountQueriesRepository.IsMemberOfAccountAsync(accountId, userId, cancellationToken))
        {
            return ApplicationResult<List<CategorySummariesOutput>>.Failure();
        }

        var listFinancialMovements = await _financialMovementQueriesRepository.GetAllFinancialMovementsByMonth(
            accountId,
            month,
            year,
            cancellationToken);

        var items = listFinancialMovements.Where(x => x.Status.Key == MovementStatus.Accomplished.Key)
            .SelectMany(x => x.CategoryParts().Select(part => new
            {
                Category = new CategorySummariesOutput.CategoryKeyOutput(part.SubCategory.RequiredCategory.Id.ToString(), part.SubCategory.RequiredCategory.Name.Value ?? string.Empty, 0),
                CategoryType = new KeyValuePair<int, string>(part.SubCategory.RequiredCategory.Type.Key, part.SubCategory.RequiredCategory.Type.Name),
                part.Value
            })).GroupBy(x => new { x.Category, x.CategoryType })
            .Select(x => new CategorySummariesOutput()
            {
                Category = x.Key.Category,
                CategoryType = new KeyValuePair<int, string>(x.Key.CategoryType.Key, x.Key.CategoryType.Value),
                Value = x.Sum(z => z.Value)
            }).ToList();

        var output = items
            .OrderBy(x => x.CategoryType.Key)
            .ThenBy(x => x.Category?.Order).ToList();

        return output;
    }
    private static int GetWeekOfMonth(DateTime date)
    {
        DateTime firstDayOfMonth = new DateTime(date.Year, date.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        int firstDayOfWeek = (int)CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;

        int offset = (int)firstDayOfMonth.DayOfWeek - firstDayOfWeek;
        offset = offset < 0 ? offset + 7 : offset;

        int weekOfMonth = (date.Day + offset - 1) / 7 + 1;

        if (weekOfMonth > 5)
        {
            weekOfMonth = 5;
        }

        return weekOfMonth;
    }
}
