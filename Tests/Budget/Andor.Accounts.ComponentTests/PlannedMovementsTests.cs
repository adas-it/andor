using System.Net.Http.Json;
using Andor.Accounts.Application.Movements;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.Accounts;
using Andor.ComponentTests.Common;
using Andor.Foundation.Application;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// Larito: the planned movements set to realize themselves, realized through the API of the account on their day (history
/// as "larito"), and the two morning notices.
/// </summary>
public sealed class PlannedMovementsTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private readonly RecordingSender _sent = new();

    public async ValueTask InitializeAsync()
    {
        _factory.TestServices = services =>
        {
            services.RemoveAll(typeof(IMessageSenderInterface));
            services.AddSingleton<IMessageSenderInterface>(_sent);
        };
        await _factory.PublishPlansAsync(1, FreePlan);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private sealed class RecordingSender : IMessageSenderInterface
    {
        public List<AccountNoticeDomainEvent> Notices { get; } = [];

        public Task PubSubSendAsync(object data, string messageId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task QueueSendAsync(object data, string messageId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task QueueSendAsync(string queueKey, object data, string messageId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task RoutedQueueSendAsync(string queueKey, object data, string messageId, CancellationToken cancellationToken)
        {
            if (data is AccountNoticeDomainEvent { Trigger: "accounts.planned-movements" } notice)
            {
                lock (Notices)
                {
                    Notices.Add(notice);
                }
            }

            return Task.CompletedTask;
        }
    }

    private sealed record Budget(Guid AccountId, HttpClient Owner, Guid OwnerId, string Sub, string AutomaticDebit, string Pix);

    private async Task<Budget> CreateAsync()
    {
        var (accountId, owner, user) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var category = await CreateCategoryAsync(owner, accountId, "Moradia");
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Internet");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Débito automático", Kind = 6 });
        var pix = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Pix", Kind = 4 });
        return new Budget(accountId, owner, user.Id, sub.Id, debit.Id, pix.Id);
    }

    private static DateTime Day(int offset) => DateTime.UtcNow.Date.AddDays(offset).AddHours(12);

    private static async Task<FinancialMovementOutput> PlanAsync(Budget b, string name, int dayOffset, string method, bool? auto = null)
        => await ReadAsync<FinancialMovementOutput>(await b.Owner.PostAsJsonAsync($"v1/account/{b.AccountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = Day(dayOffset), Name = name, Value = 95.5m, SubCategoryId = Guid.Parse(b.Sub), PaymentMethodId = Guid.Parse(method),
                StatusId = 2, AutoRealize = auto,
            }, ComponentTestJson.Options));

    private static async Task<FinancialMovementOutput> GetAsync(Budget b, Guid id)
        => await ReadAsync<FinancialMovementOutput>(await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/{id}"));

    private async Task<PlannedMovementsRunResult> RunAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<PlannedMovementsRunner>()
            .RunAsync(DateOnly.FromDateTime(DateTime.UtcNow), CancellationToken.None);
    }

    [Fact]
    public async Task AutoRealize_DefaultsToTrueForAutomaticDebitOnly_AndTheRequestOverridesIt()
    {
        var b = await CreateAsync();

        (await PlanAsync(b, "MEO", 5, b.AutomaticDebit)).AutoRealize.Should().BeTrue();
        (await PlanAsync(b, "Condominio", 5, b.Pix)).AutoRealize.Should().BeFalse();
        (await PlanAsync(b, "Agua", 5, b.AutomaticDebit, auto: false)).AutoRealize.Should().BeFalse();
        (await PlanAsync(b, "Luz", 5, b.Pix, auto: true)).AutoRealize.Should().BeTrue();
    }

    [Fact]
    public async Task TheMorningRun_RealizesWhatIsDue_ThroughTheActor_AndLeavesTheRest()
    {
        var b = await CreateAsync();
        var due = await PlanAsync(b, "MEO", -1, b.AutomaticDebit);
        var today = await PlanAsync(b, "NOS", 0, b.AutomaticDebit);
        var future = await PlanAsync(b, "EDP", 2, b.AutomaticDebit);
        var manual = await PlanAsync(b, "Condominio", -1, b.Pix);

        var result = await RunAsync();

        result.Realized.Should().Be(2);
        (await GetAsync(b, due.Id)).StatusCode.Should().Be("realized");
        (await GetAsync(b, today.Id)).StatusCode.Should().Be("realized");
        (await GetAsync(b, future.Id)).StatusCode.Should().Be("planned");
        (await GetAsync(b, manual.Id)).StatusCode.Should().Be("planned");

        var history = await ReadAsync<List<MovementHistoryEventOutput>>(
            await b.Owner.GetAsync($"v1/account/{b.AccountId}/financial-movement/{due.Id}/history"));
        var change = history.First();
        change.Action.Should().Be("status_changed");
        change.Origin.Should().Be("system");
        change.OriginDetail.Should().Be("larito");
        change.Actor.Should().BeNull();
    }

    [Fact]
    public async Task TheMorningRun_IsIdempotent()
    {
        var b = await CreateAsync();
        _ = await PlanAsync(b, "MEO", -1, b.AutomaticDebit);

        (await RunAsync()).Realized.Should().Be(1);
        var sent = _sent.Notices.Count;

        (await RunAsync()).Realized.Should().Be(0);
        _sent.Notices.Count.Should().Be(sent);
    }

    [Fact]
    public async Task Realized_TellsTheMembersInTheBellAndByEmail()
    {
        var b = await CreateAsync();
        _ = await PlanAsync(b, "MEO", -1, b.AutomaticDebit);

        _ = await RunAsync();

        var notice = _sent.Notices.Single(n => n.Type == PlannedMovementNotices.AutoRealizedType);
        notice.UserId.Should().Be(b.OwnerId);
        notice.Channels.Should().BeEquivalentTo("in_app", "email");
        notice.Values["<count>"].Should().Be("1");
        notice.Values["<list>"].Should().Contain("MEO").And.Contain("95.50");
        notice.IdempotencyKey.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task DueSoon_ListsWhatFallsInTheNext3Days_ByEmail_WithWhoNeedsScheduling()
    {
        var b = await CreateAsync();
        _ = await PlanAsync(b, "EDP", 2, b.AutomaticDebit);
        _ = await PlanAsync(b, "Condominio", 3, b.Pix);
        _ = await PlanAsync(b, "Seguro", 4, b.Pix);

        var result = await RunAsync();

        result.Listed.Should().Be(2);
        var notice = _sent.Notices.Single(n => n.Type == PlannedMovementNotices.DueSoonType);
        notice.Channels.Should().BeEquivalentTo("email");
        notice.Values["<list>"].Should().Contain("EDP").And.Contain("🤖").And.Contain("Condominio").And.Contain("⏰").And.NotContain("Seguro");
        _sent.Notices.Should().NotContain(n => n.Type == PlannedMovementNotices.AutoRealizedType);
    }

    [Fact]
    public async Task EditingAutoRealize_ChangesTheFlag_AndAnEditWithoutItKeepsIt()
    {
        var b = await CreateAsync();
        var created = await PlanAsync(b, "MEO", 3, b.AutomaticDebit);

        RegisterFinancialMovementInput Edit(bool? auto) => new()
        {
            Date = created.Date, Name = "MEO", Value = 99, SubCategoryId = Guid.Parse(b.Sub), PaymentMethodId = Guid.Parse(b.AutomaticDebit),
            StatusId = 2, AutoRealize = auto,
        };

        var off = await ReadAsync<FinancialMovementOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{created.Id}", Edit(false), ComponentTestJson.Options));
        off.AutoRealize.Should().BeFalse();

        var kept = await ReadAsync<FinancialMovementOutput>(await b.Owner.PutAsJsonAsync(
            $"v1/account/{b.AccountId}/financial-movement/{created.Id}", Edit(null), ComponentTestJson.Options));
        kept.AutoRealize.Should().BeFalse();
    }
}
