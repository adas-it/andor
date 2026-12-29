using System.Net;
using System.Net.Http.Json;
using Andor.Accounts.Contracts.Entitlements;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.FinancialMovements.Resquests;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.Planning;
using Andor.Accounts.Domain.Ai;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Infrastructure.Context;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;
using Limits = Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits;

namespace Andor.Accounts.ComponentTests;

/// <summary>Spec plano-uso: GET usage and GET attachments/largest.</summary>
public sealed class UsageTests : IAsyncLifetime
{
    private readonly AccountsApiFactory _factory = new();
    private AccountsTestApi Api => new(_factory);

    public async ValueTask InitializeAsync()
        => await _factory.PublishPlansAsync(1, FreePlan with
        {
            Limits = new Dictionary<string, long?>(FreePlan.Limits) { [Limits.AiImportsMonthly] = 15, [Limits.HistoryMonths] = 12 },
        });

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static DateOnly ThisMonth => new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1);

    private async Task SeedAiAsync(Guid accountId, Guid ownerId, Guid userId, string kind, int count)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AccountsContext>();
        var usage = AiUsage.New(accountId, ownerId, ThisMonth, "claude-haiku-5-5", userId, kind);
        for (var i = 0; i < count; i++)
        {
            usage.Add(new AiTokens(10, 10), 2, true);
        }

        _ = context.Set<AiUsage>().Add(usage);
        _ = await context.SaveChangesAsync();
    }

    private static MultipartFormDataContent File(string kind, int size)
    {
        var file = new ByteArrayContent(Enumerable.Repeat((byte)7, size).ToArray());
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { file, "file", $"{kind}.pdf" }, { new StringContent(kind), "kind" } };
    }

    private static async Task<FinancialMovementOutput> MovementAsync(HttpClient owner, Guid accountId, DateTime date)
    {
        var category = await CreateCategoryAsync(owner, accountId, $"Cat {Guid.NewGuid():N}"[..10]);
        var sub = await CreateSubCategoryAsync(owner, accountId, category.Id, "Sub");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = $"Debito {Guid.NewGuid():N}"[..12], Kind = 2 });
        return await ReadAsync<FinancialMovementOutput>(await owner.PostAsJsonAsync($"v1/account/{accountId}/financial-movement",
            new RegisterFinancialMovementInput
            {
                Date = date, Name = "CONTINENTE", Value = 10, SubCategoryId = Guid.Parse(sub.Id), PaymentMethodId = Guid.Parse(debit.Id), StatusId = 2,
            }, ComponentTestJson.Options));
    }

    [Fact]
    public async Task Ai_ByKindForTheOwner_ByMemberForTheAccount_RenewsOnTheFirst()
    {
        var (accountId, owner, ownerUser) = await Api.CreateBudgetAsync();
        var otherAccount = await CreateSecondBudgetAsync(owner);
        var (member, memberUser) = await Api.AddMemberAsync(owner, accountId, PermissionType.Editor);
        await SeedAiAsync(accountId, ownerUser.Id, ownerUser.Id, AiUsageKinds.DocumentRead, 5);
        await SeedAiAsync(accountId, ownerUser.Id, memberUser.Id, AiUsageKinds.StatementRead, 2);
        await SeedAiAsync(otherAccount, ownerUser.Id, ownerUser.Id, AiUsageKinds.DocumentRead, 3);
        await SeedAiAsync(accountId, ownerUser.Id, memberUser.Id, AiUsageKinds.ChatQuestion, 4);

        var usage = await ReadAsync<AccountUsageOutput>(await member.GetAsync($"v1/account/{accountId}/usage", TestContext.Current.CancellationToken));

        usage.BillingOwner.UserId.Should().Be(ownerUser.Id.ToString());
        usage.BillingOwner.IsMe.Should().BeFalse();
        usage.Ai.Used.Should().Be(10, "the limit is the billing owner's: every account counts, Larito does not");
        usage.Ai.Limit.Should().Be(15);
        usage.Ai.ByKind.Should().BeEquivalentTo([new UsageKindCountOutput("document_read", 8, 16),
            new UsageKindCountOutput("statement_read", 2, 4), new UsageKindCountOutput("chat_question", 4, 8)]);
        usage.Ai.Credits.Should().Be(new UsageCreditsOutput(28, null), "the plan has no credits set");
        usage.Ai.ByMember.Select(m => (m.UserId, m.Count, m.Credits)).Should()
            .BeEquivalentTo([(ownerUser.Id.ToString(), 5, 10L), (memberUser.Id.ToString(), 6, 12L)], "only members of this account");
        usage.Ai.RenewsOn.Should().Be(ThisMonth.AddMonths(1).ToString("yyyy-MM-dd"));
        usage.Plan.Code.Should().Be("free");
        usage.Plan.IsDefault.Should().BeTrue();
        usage.Limits[Limits.BudgetsMax].Used.Should().Be(2);
        usage.Limits[Limits.BudgetsMax].Names.Should().HaveCount(2);
        usage.Limits[Limits.MembersMax].Used.Should().Be(2);
    }

    /// <summary>Assets reads broker files on its own and charges them here.</summary>
    [Fact]
    public async Task Ai_ReadingsOfAPlanningService_CountAsImports_OnlyWhenUsable()
    {
        var (accountId, owner, ownerUser) = await Api.CreateBudgetAsync();
        var (viewer, _) = await Api.AddMemberAsync(owner, accountId, PermissionType.Viewer);
        await SeedAiAsync(accountId, ownerUser.Id, ownerUser.Id, AiUsageKinds.DocumentRead, 13);
        var url = $"v1/account/{accountId}/planning/ai-usage";
        var token = TestContext.Current.CancellationToken;
        Task<PlanningAiBalanceOutput> Balance() => GetBalanceAsync(owner, url);

        (await owner.PostAsJsonAsync(url, new PlanningAiUsageInput("claude-haiku-5-5", 3000, 800, true), ComponentTestJson.Options, token)).EnsureSuccessStatusCode();
        (await owner.PostAsJsonAsync(url, new PlanningAiUsageInput("claude-haiku-5-5", -5, 800, false), ComponentTestJson.Options, token)).EnsureSuccessStatusCode();
        (await Balance()).Should().Be(new PlanningAiBalanceOutput(true, 14, 15));

        (await owner.PostAsJsonAsync(url, new PlanningAiUsageInput("claude-haiku-5-5", 3000, 800, true), ComponentTestJson.Options, token)).EnsureSuccessStatusCode();
        (await Balance()).Should().Be(new PlanningAiBalanceOutput(false, 15, 15));

        (await viewer.GetAsync(url, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PostAsJsonAsync(url, new PlanningAiUsageInput("claude-haiku-5-5", 1, 1, true), ComponentTestJson.Options, token))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static async Task<PlanningAiBalanceOutput> GetBalanceAsync(HttpClient client, string url)
        => await ReadAsync<PlanningAiBalanceOutput>(await client.GetAsync(url, TestContext.Current.CancellationToken));

    [Fact]
    public async Task Ai_OnceThePlanHasCredits_TheImportsAreNotLimitedApart()
    {
        await _factory.PublishPlansAsync(2, FreePlan with
        {
            Limits = new Dictionary<string, long?>(FreePlan.Limits) { [Limits.AiImportsMonthly] = 15, [Limits.AiCreditsMonthly] = 200 },
        });
        var (accountId, owner, ownerUser) = await Api.CreateBudgetAsync();
        await SeedAiAsync(accountId, ownerUser.Id, ownerUser.Id, AiUsageKinds.DocumentRead, 5);

        var usage = await ReadAsync<AccountUsageOutput>(await owner.GetAsync($"v1/account/{accountId}/usage", TestContext.Current.CancellationToken));

        usage.Ai.Credits.Should().Be(new UsageCreditsOutput(10, 200));
        usage.Ai.Used.Should().Be(5);
        usage.Ai.Limit.Should().BeNull();
    }

    [Fact]
    public async Task Storage_IsSummedAcrossTheOwnersAccounts_WithTheKindsOfThisAccount_AndLargestFiles()
    {
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        var second = await CreateSecondBudgetAsync(owner);
        var here = await MovementAsync(owner, accountId, DateTime.UtcNow);
        var there = await MovementAsync(owner, second, DateTime.UtcNow);
        (await owner.PostAsync($"v1/account/{accountId}/financial-movement/{here.Id}/attachments", File("invoice", 600_000), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await owner.PostAsync($"v1/account/{accountId}/financial-movement/{here.Id}/attachments", File("other", 100_000), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        (await owner.PostAsync($"v1/account/{second}/financial-movement/{there.Id}/attachments", File("invoice", 400_000), TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        var usage = await ReadAsync<AccountUsageOutput>(await owner.GetAsync($"v1/account/{accountId}/usage", TestContext.Current.CancellationToken));

        usage.Storage.UsedMb.Should().Be(Math.Round(1_100_000m / (1024 * 1024), 1));
        usage.Storage.LimitMb.Should().Be(50);
        usage.Storage.ByKind.Select(k => k.Kind).Should().BeEquivalentTo("invoice", "other");

        var largest = await ReadAsync<List<LargestAttachmentOutput>>(await owner.GetAsync($"v1/account/{accountId}/attachments/largest?take=20", TestContext.Current.CancellationToken));
        largest.Select(f => f.SizeBytes).Should().Equal(600_000, 100_000);
        largest[0].MovementName.Should().Be("CONTINENTE");
    }

    [Fact]
    public async Task History_CountsTheHiddenMonths()
    {
        await _factory.PublishPlansAsync(2, BudgetVsActualTests.Unlimited());
        var (accountId, owner, _) = await Api.CreateBudgetAsync();
        // old movements are written before the plan limits the history: writes in locked months are refused (avisos-limite)
        _ = await MovementAsync(owner, accountId, DateTime.UtcNow.AddMonths(-15));
        await _factory.PublishPlansAsync(3, FreePlan);

        var usage = await ReadAsync<AccountUsageOutput>(await owner.GetAsync($"v1/account/{accountId}/usage", TestContext.Current.CancellationToken));

        var first = DateTime.UtcNow.AddMonths(-11);
        usage.History.LimitMonths.Should().Be(12);
        usage.History.OldestVisible.Should().Be($"{first.Year:D4}-{first.Month:D2}");
        usage.History.HiddenMonths.Should().Be(4);
    }

    [Fact]
    public async Task Outsider_CannotReadTheUsage()
    {
        var (accountId, _, _) = await Api.CreateBudgetAsync();
        var (_, outsider, _) = await Api.CreateBudgetAsync();

        (await outsider.GetAsync($"v1/account/{accountId}/usage", TestContext.Current.CancellationToken)).StatusCode.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }

    private static async Task<Guid> CreateSecondBudgetAsync(HttpClient owner)
    {
        var currency = Andor.Shared.Lookups.Currency.GetByISO("BRL").Id.ToString();
        var created = await ReadAsync<Andor.Accounts.Contracts.Accounts.Responses.AccountOutput>(
            await owner.PostAsJsonAsync("v1/Account", new Andor.Accounts.Contracts.AccountInput("Casa", currency), ComponentTestJson.Options));
        return Guid.Parse(created.Id);
    }
}
