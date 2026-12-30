using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Ai.Documents;
using Andor.Accounts.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Assistant;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.Currencies.Repositories;
using Andor.Authorizations.Application;
using Andor.Authorizations.Domain;
using Andor.Authorizations.Domain.Entitlements;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// The rules belong to one account: the same bill, sent by the same person to accounts with different rules, gives a different
/// movement in each. The rules are saved by the API and read back from the database; the documents are made up and no AI is called.
/// </summary>
public sealed class DocumentRulesPerAccountTests : IAsyncLifetime
{
    private const string Indaqua = "INDAQUA", Galp = "GALP";

    /// <summary>What was read, the same for every account: the services and what each costs, without a category.</summary>
    private static readonly Dictionary<string, (string Label, string Service, decimal Amount)[]> Bills = new()
    {
        [Indaqua] = [("Água", "water", 30m), ("Saneamento", "sewage", 18m), ("Resíduos sólidos", "waste", 12m)],
        [Galp] = [("Eletricidade", "electricity", 74m), ("Gás natural", "natural_gas", 26m)],
    };

    private readonly AccountsApiFactory _factory = new();
    private readonly SameReading _extractor = new();
    private HttpClient _person = null!;
    private Guid _userId;
    private string _currencyId = null!;

    public DocumentRulesPerAccountTests() => _factory.TestServices = services =>
    {
        services.RemoveAll<IDocumentExtractor>();
        _ = services.AddSingleton<IDocumentExtractor>(_extractor);
    };

    public async ValueTask InitializeAsync()
    {
        await _factory.PublishPlansAsync(1, FreePlan with
        {
            Limits = new Dictionary<string, long?>(FreePlan.Limits) { [EntitlementCatalog.Limits.AiImportsMonthly] = 50 },
        });
        var (_, owner, user) = await new AccountsTestApi(_factory).CreateBudgetAsync("EUR");
        (_person, _userId) = (owner, user.Id);
        using var scope = _factory.Services.CreateScope();
        _currencyId = (await scope.ServiceProvider.GetRequiredService<ICommandsCurrencyRepository>().GetByIsoAsync("EUR", CancellationToken.None))!.Id.ToString();
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    /// <summary>Reads any file as the bill it is named after; the model is never told about the rules.</summary>
    private sealed class SameReading : IDocumentExtractor
    {
        public bool IsConfigured => true;

        public Task<ExtractionResult> ExtractAsync(DocumentFile file, ExtractionContext context, CancellationToken cancellationToken)
        {
            var supplier = Path.GetFileNameWithoutExtension(file.FileName);
            var parts = Bills[supplier];
            return Task.FromResult(new ExtractionResult(ExtractionStatus.Ok, new ProposedMovement
            {
                DocumentType = "invoice", Type = "expense", Name = supplier, Amount = parts.Sum(p => p.Amount), Currency = "EUR",
                IssueDate = context.Today.ToString("yyyy-MM-dd"), DueDate = context.Today.AddDays(10).ToString("yyyy-MM-dd"),
                Lines = [.. parts.Select(p => new ProposedLine { Label = p.Label, Amount = p.Amount })],
            }, 1, 1, "fake"));
        }
    }

    private sealed record Budget(Guid Id, Guid Method, IReadOnlyDictionary<string, Guid> SubCategories);

    /// <summary>One more account of the same person, with its own categories.</summary>
    private async Task<Budget> AccountAsync(params string[] subCategories)
    {
        var created = await ReadAsync<AccountOutput>(await _person.PostAsJsonAsync("v1/Account", new AccountInput("Casa", _currencyId),
            ComponentTestJson.Options, TestContext.Current.CancellationToken));
        var id = Guid.Parse(created.Id);
        var category = await CreateCategoryAsync(_person, id, "Habitação teste");
        var ids = new Dictionary<string, Guid>();
        foreach (var name in subCategories)
        {
            ids[name] = Guid.Parse((await CreateSubCategoryAsync(_person, id, category.Id, name)).Id);
        }

        var method = await CreatePaymentMethodAsync(_person, id, new CreatePaymentMethodInput { Name = "Débito direto teste", Kind = 6 });
        return new Budget(id, Guid.Parse(method.Id), ids);
    }

    private static string RulesUrl(Budget b) => $"v1/account/{b.Id}/assistant/rules";

    private async Task<DocumentRuleOutput> SaveAsync(Budget b, DocumentRuleInput rule)
        => await ReadAsync<DocumentRuleOutput>(await _person.PostAsJsonAsync(RulesUrl(b), rule, ComponentTestJson.Options, TestContext.Current.CancellationToken));

    private static DocumentRuleInput Single(Budget b, string supplier, string subCategory)
        => new() { Kind = "single_line", Supplier = supplier, SubCategoryId = b.SubCategories[subCategory] };

    private static DocumentRuleInput Split(Budget b, string supplier, params (string Match, string SubCategory)[] parts)
        => new() { Kind = "split_by_service", Supplier = supplier, Parts = [.. parts.Select(p => new DocumentRulePart(p.Match, b.SubCategories[p.SubCategory]))] };

    /// <summary>The very same bytes for every account.</summary>
    private async Task<AiDraftOutput> ImportAsync(Budget b, string supplier)
    {
        var file = new ByteArrayContent(Encoding.ASCII.GetBytes($"%PDF-1.4 {supplier} /Type /Page"));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        using var form = new MultipartFormDataContent { { file, "file", $"{supplier}.pdf" } };
        return await ReadAsync<AiDraftOutput>(await _person.PostAsync($"v1/account/{b.Id}/financial-movement/ai-draft", form, TestContext.Current.CancellationToken));
    }

    /// <summary>The same document in Larito's chat (and in the connector).</summary>
    private async Task<MovementProposal> ChatAsync(Budget b, string supplier)
    {
        var parts = Bills[supplier];
        using var scope = _factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IUserContextAccessor>().CurrentUser = new ApplicationUser(_userId, "Users", true, "TenantA");
        var service = scope.ServiceProvider.GetRequiredService<IDocumentReadingsService>();
        var reading = await service.SubmitAsync(AccountId.Load(b.Id), _userId, "bill.pdf", new DocumentContent
        {
            DocumentType = "invoice", Issuer = new DocumentIssuer { Name = supplier }, Currency = "EUR", Total = parts.Sum(p => p.Amount),
            DueDate = DateTime.UtcNow.AddDays(10).ToString("yyyy-MM-dd"),
            Parts = [.. parts.Select(p => new DocumentPart { Label = p.Label, Service = p.Service, Amount = p.Amount })],
        }, TestContext.Current.CancellationToken);
        return await service.ProposeAsync(AccountId.Load(b.Id), reading.Data!, new MovementChoices { PaymentMethodId = b.Method }, TestContext.Current.CancellationToken);
    }

    /// <summary>The value in each category, and that each one is a category of that account.</summary>
    private static void ShouldBe(MovementDraftOutput draft, Budget b, params (string SubCategory, decimal Value)[] expected)
    {
        var actual = draft.Lines is { Count: > 0 } lines
            ? lines.Select(l => (l.SubCategory!.Id, l.Value))
            : [(draft.SubCategory!.Id, draft.Value!.Value)];
        actual.Should().BeEquivalentTo(expected.Select(e => (b.SubCategories[e.SubCategory].ToString(), e.Value)));
    }

    private async Task BothWaysShouldBe(Budget b, string supplier, DocumentRuleOutput rule, params (string SubCategory, decimal Value)[] expected)
    {
        var import = await ImportAsync(b, supplier);
        ShouldBe(import.Draft, b, expected);
        import.AppliedRules.Should().ContainSingle().Which.Id.Should().Be(rule.Id);

        var chat = await ChatAsync(b, supplier);
        chat.Missing.Should().BeEmpty();
        ShouldBe(chat.Output!.Draft, b, expected);
        chat.Output.AppliedRules.Should().ContainSingle().Which.Id.Should().Be(rule.Id);
    }

    [Fact]
    public async Task TheSameWaterBill_FollowsTheRuleOfEachAccount()
    {
        var single = await AccountAsync("Água T");
        var three = await AccountAsync("Água T", "Saneamento T", "Resíduos T");
        var two = await AccountAsync("Água T", "Taxas T");
        var none = await AccountAsync("Água T");
        var singleRule = await SaveAsync(single, Single(single, Indaqua, "Água T"));
        var threeRule = await SaveAsync(three, Split(three, Indaqua, ("água", "Água T"), ("saneamento", "Saneamento T"), ("resíduos", "Resíduos T")));
        var twoRule = await SaveAsync(two, Split(two, Indaqua, ("água", "Água T"), ("saneamento", "Taxas T"), ("resíduos", "Taxas T")));

        await BothWaysShouldBe(single, Indaqua, singleRule, ("Água T", 60m));
        await BothWaysShouldBe(three, Indaqua, threeRule, ("Água T", 30m), ("Saneamento T", 18m), ("Resíduos T", 12m));
        await BothWaysShouldBe(two, Indaqua, twoRule, ("Água T", 30m), ("Taxas T", 30m));

        // an account without a rule gets none of the others
        (await ImportAsync(none, Indaqua)).AppliedRules.Should().BeNullOrEmpty();
        (await ChatAsync(none, Indaqua)).Missing.Should().Contain("subcategory");
    }

    [Fact]
    public async Task TheSameEnergyBill_FollowsTheRuleOfEachAccount()
    {
        var split = await AccountAsync("Eletricidade T", "Gás T");
        var swapped = await AccountAsync("Luz da casa T", "Aquecimento T");
        var single = await AccountAsync("Energia T");
        var splitRule = await SaveAsync(split, Split(split, Galp, ("electricity", "Eletricidade T"), ("natural_gas", "Gás T")));
        var swappedRule = await SaveAsync(swapped, Split(swapped, Galp, ("gás", "Aquecimento T"), ("eletricidade", "Luz da casa T")));
        var singleRule = await SaveAsync(single, Single(single, Galp, "Energia T"));

        await BothWaysShouldBe(split, Galp, splitRule, ("Eletricidade T", 74m), ("Gás T", 26m));
        await BothWaysShouldBe(swapped, Galp, swappedRule, ("Luz da casa T", 74m), ("Aquecimento T", 26m));
        await BothWaysShouldBe(single, Galp, singleRule, ("Energia T", 100m));
    }

    [Fact]
    public async Task ChangingOrDeletingARule_InOneAccount_LeavesTheOtherAsItWas()
    {
        var first = await AccountAsync("Água T", "Saneamento T", "Resíduos T");
        var second = await AccountAsync("Água T");
        _ = await SaveAsync(first, Single(first, Indaqua, "Água T"));
        var secondRule = await SaveAsync(second, Single(second, Indaqua, "Água T"));

        // the same supplier again: it replaces the rule of this account only
        var changed = await SaveAsync(first, Split(first, Indaqua, ("água", "Água T"), ("saneamento", "Saneamento T"), ("resíduos", "Resíduos T")));

        await BothWaysShouldBe(first, Indaqua, changed, ("Água T", 30m), ("Saneamento T", 18m), ("Resíduos T", 12m));
        await BothWaysShouldBe(second, Indaqua, secondRule, ("Água T", 60m));

        (await _person.DeleteAsync($"{RulesUrl(first)}/{changed.Id}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();

        (await ImportAsync(first, Indaqua)).AppliedRules.Should().BeNullOrEmpty();
        await BothWaysShouldBe(second, Indaqua, secondRule, ("Água T", 60m));
    }

    [Fact]
    public async Task ARule_IsNotReachableThroughAnotherAccount_NorUsesItsCategories()
    {
        var first = await AccountAsync("Água T");
        var second = await AccountAsync("Água T");
        var rule = await SaveAsync(first, Single(first, Indaqua, "Água T"));

        // the person is a member of both, so only the account in the address decides
        var listed = await _person.GetStringAsync(RulesUrl(second), TestContext.Current.CancellationToken);
        var changed = await _person.PutAsJsonAsync($"{RulesUrl(second)}/{rule.Id}", Single(second, Indaqua, "Água T"), ComponentTestJson.Options,
            TestContext.Current.CancellationToken);
        var deleted = await _person.DeleteAsync($"{RulesUrl(second)}/{rule.Id}", TestContext.Current.CancellationToken);
        var foreign = await _person.PostAsJsonAsync(RulesUrl(second), Single(first, Indaqua, "Água T"), ComponentTestJson.Options,
            TestContext.Current.CancellationToken);

        listed.Should().NotContain(rule.Id.ToString());
        changed.IsSuccessStatusCode.Should().BeFalse();
        deleted.StatusCode.Should().Be(HttpStatusCode.NotFound);
        foreign.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await BothWaysShouldBe(first, Indaqua, rule, ("Água T", 60m));
    }

    /// <summary>
    /// Each service carries its own taxes, so there is no part of the bill for them alone: the category given to the taxes gets
    /// nothing. To change when a rule can take the taxes apart.
    /// </summary>
    [Fact]
    public async Task ACategoryForTheTaxesAlone_GetsNothingToday()
    {
        var account = await AccountAsync("Eletricidade T", "Gás T", "Impostos T");
        var rule = await SaveAsync(account, Split(account, Galp, ("eletricidade", "Eletricidade T"), ("gás", "Gás T"), ("imposto IVA", "Impostos T")));

        await BothWaysShouldBe(account, Galp, rule, ("Eletricidade T", 74m), ("Gás T", 26m));
    }
}
