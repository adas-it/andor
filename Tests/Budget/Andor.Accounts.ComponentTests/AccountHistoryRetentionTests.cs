using System.Net.Http.Json;
using Andor.Accounts.Application.Queries;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>The account history keeps 12 months: older events go, the rest stays, and the counters follow.</summary>
public sealed class AccountHistoryRetentionTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync() => await _factory.PublishPlansAsync(1, FreePlan);

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private async Task AgeAccountEventsAsync(Guid accountId, DateTime occurredAt)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        foreach (var e in await context.Set<AccountEvent>().Where(x => x.AccountId == accountId).ToListAsync(TestContext.Current.CancellationToken))
        {
            context.Entry(e).Property(x => x.OccurredAt).CurrentValue = occurredAt;
        }

        _ = await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<T> WithQueriesAsync<T>(Func<IAccountHistoryQueries, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IAccountHistoryQueries>());
    }

    [Fact]
    public async Task Purge_RemovesTheEventsOlderThanTheCutoff_AndKeepsTheRecentOnes()
    {
        var (oldAccount, _, _) = await Api.CreateBudgetAsync();
        var (recentAccount, _, _) = await Api.CreateBudgetAsync();
        await AgeAccountEventsAsync(oldAccount, DateTime.UtcNow.AddMonths(-13));

        var purged = await WithQueriesAsync(q => q.PurgeAsync(DateTime.UtcNow.AddMonths(-AccountEvent.RetentionMonths),
            TestContext.Current.CancellationToken));

        purged.Should().BeGreaterThan(0);
        var epoch = DateTime.UtcNow.AddYears(-5);
        var left = await WithQueriesAsync(q => q.AccountEventsAsync(oldAccount, epoch, null, null, null, 50, TestContext.Current.CancellationToken));
        var kept = await WithQueriesAsync(q => q.AccountEventsAsync(recentAccount, epoch, null, null, null, 50, TestContext.Current.CancellationToken));
        left.Should().BeEmpty();
        kept.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Purge_OfAnEmptyHistory_RemovesNothing()
    {
        var purged = await WithQueriesAsync(q => q.PurgeAsync(DateTime.UtcNow.AddYears(-20), TestContext.Current.CancellationToken));

        purged.Should().Be(0);
    }

    [Fact]
    public async Task CountSince_CountsTheAccountEventsAfterTheDate_AndTheMovementEventsOnlyWhenAsked()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Casa");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Aluguel");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new() { Name = "Débito", Kind = 2 });
        (await owner.PostAsJsonAsync($"v1/account/{accountId}/financial-movement", new RegisterFinancialMovementInput
        {
            Date = DateTime.UtcNow, Name = "Aluguel", Value = 900m, SubCategoryId = Guid.Parse(sub.Id), PaymentMethodId = Guid.Parse(debit.Id),
            StatusId = 1,
        }, ComponentTestJson.Options, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var since = DateTime.UtcNow.AddDays(-1);

        var accountOnly = await WithQueriesAsync(q => q.CountSinceAsync(accountId, since, false, TestContext.Current.CancellationToken));
        var withMovements = await WithQueriesAsync(q => q.CountSinceAsync(accountId, since, true, TestContext.Current.CancellationToken));
        var future = await WithQueriesAsync(q => q.CountSinceAsync(accountId, DateTime.UtcNow.AddDays(1), true, TestContext.Current.CancellationToken));

        accountOnly.Should().BeGreaterThan(0);
        withMovements.Should().Be(accountOnly + 1);
        future.Should().Be(0);
    }

    [Fact]
    public async Task Currency_IsTheIsoOfTheAccount_OrNullForAnUnknownOne()
    {
        var (accountId, _, _) = await Api.CreateBudgetAsync("EUR");

        var known = await WithQueriesAsync(q => q.CurrencyAsync(accountId, TestContext.Current.CancellationToken));
        var unknown = await WithQueriesAsync(q => q.CurrencyAsync(Guid.NewGuid(), TestContext.Current.CancellationToken));

        known.Should().Be("EUR");
        unknown.Should().BeNull();
    }
}
