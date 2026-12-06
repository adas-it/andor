using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Application.Entitlements;
using Andor.Accounts.Contracts;
using Andor.Accounts.Contracts.Budgets;
using Andor.Accounts.Contracts.Categories;
using Andor.Accounts.Contracts.Invites;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.SubCategories;
using Andor.Accounts.Domain.Accounts;
using Andor.Accounts.Domain.Accounts.ValueObjects;
using Andor.Accounts.Domain.FinancialMovements;
using Andor.Accounts.Domain.FinancialMovements.ValueObjects;
using Andor.Accounts.Domain.MovementStatuses;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Domain.SubCategories;
using Andor.Accounts.Infrastructure.Context;
using Andor.Authorizations.Domain.Entitlements;
using Andor.ComponentTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Accounts.Benchmarks;

/// <summary>
/// Builds one family budget the way the app does (account, default categories/subcategories/payment methods, cards, a
/// second member, annual budgets — all through the real endpoints) and then bulk-writes synthetic movements created with
/// the domain factory (<see cref="FinancialMovement.Create"/>), so every column is what the app would store.
/// </summary>
internal sealed class Seeder(BenchHost host, int perMonth, int months, int seed, bool rich = false)
{
    public static readonly TestUser Owner = new(Guid.Parse("b0000000-0000-0000-0000-000000000001"), "Users");
    public static readonly TestUser Partner = new(Guid.Parse("b0000000-0000-0000-0000-000000000002"), "Users");
    public static readonly TestUser Teen = new(Guid.Parse("b0000000-0000-0000-0000-000000000003"), "Users");

    private readonly Random _random = new(seed);

    public sealed record Summary(Guid AccountId, int Movements, int Lines, int Deleted, int Planned, int CardPurchases, int InvoicePayments,
        int Splits, int Categories, int SubCategories, int PaymentMethods, int Members, int Invites, double Seconds);

    public async Task<Summary> RunAsync()
    {
        var watch = Stopwatch.StartNew();
        await PublishUnlimitedPlanAsync(host);

        var owner = host.CreateAuthenticatedClient(Owner);
        var brl = Andor.Shared.Lookups.Currency.GetByISO("BRL");
        var accountId = Guid.Parse(await DataIdAsync(await owner.PostAsJsonAsync("v1/Account",
            new AccountInput("Family", brl.Id.ToString()), ComponentTestJson.Options)));
        await EnsureAsync(await owner.PostAsync($"v1/account/{accountId}/seed", null));

        // bank accounts and cards with closing/due days, as a family would add them
        foreach (var input in new[]
                 {
                     new CreatePaymentMethodInput { Name = "Conta Itaú", Kind = (int)PaymentMethodKind.Debit },
                     new CreatePaymentMethodInput { Name = "Conta Nubank", Kind = (int)PaymentMethodKind.Debit },
                     new CreatePaymentMethodInput { Name = "Pix Itaú", Kind = (int)PaymentMethodKind.Pix },
                     new CreatePaymentMethodInput { Name = "Nubank", Kind = (int)PaymentMethodKind.Credit, ClosingDay = 3, DueDay = 10 },
                     new CreatePaymentMethodInput { Name = "Itaú Visa", Kind = (int)PaymentMethodKind.Credit, ClosingDay = 25, DueDay = 5 },
                     new CreatePaymentMethodInput { Name = "XP Black", Kind = (int)PaymentMethodKind.Credit, ClosingDay = 12, DueDay = 20 },
                 })
        {
            await EnsureAsync(await owner.PostAsJsonAsync($"v1/account/{accountId}/payment-method", input, ComponentTestJson.Options));
        }

        await AddMemberAsync(owner, accountId, Partner, PermissionType.Editor);
        if (rich)
        {
            await RichClassificationAsync(owner, accountId);
        }

        var (movements, lines, deleted, planned, purchases, payments, splits) = await MovementsAsync(accountId);
        await BudgetsAsync(owner, accountId);

        await using var context = new AccountsContext(BenchDatabase.Options());
        var account = await context.Account.AsNoTracking().SingleAsync(a => a.Id == AccountId.Load(accountId));
        return new Summary(accountId, movements, lines, deleted, planned, purchases, payments, splits, account.Categories.Count,
            account.SubCategories.Count, account.PaymentMethods.Count, account.Members.Count, account.Invites.Count, watch.Elapsed.TotalSeconds);
    }

    public static async Task PublishUnlimitedPlanAsync(BenchHost host)
    {
        using var scope = host.Services.CreateScope();
        var features = EntitlementCatalog.All.Where(d => d.Kind == EntitlementKind.Feature).ToDictionary(d => d.Key, _ => true);
        var limits = EntitlementCatalog.All.Where(d => d.Kind != EntitlementKind.Feature).ToDictionary(d => d.Key, _ => (long?)null);
        await scope.ServiceProvider.GetRequiredService<IEntitlementsProjection>()
            .ApplyPlanCatalogAsync(1, [new PlanSnapshotInput("free", "Free", true, features, limits)], CancellationToken.None);
    }

    private async Task AddMemberAsync(HttpClient owner, Guid accountId, TestUser user, PermissionType role)
    {
        await EnsureAsync(await owner.PostAsJsonAsync($"v1/account/{accountId}/invites", new InviteInput(null, user.Id, role.Key),
            ComponentTestJson.Options));
        using var invites = JsonDocument.Parse(await owner.GetStringAsync($"v1/account/{accountId}/invites"));
        var invite = invites.RootElement.GetProperty("data").GetProperty("items").EnumerateArray()
            .First(i => Guid.TryParse(i.GetProperty("userId").GetString(), out var id) && id == user.Id);
        var client = host.CreateAuthenticatedClient(user);
        await EnsureAsync(await client.PostAsJsonAsync($"v1/account/{accountId}/invites/{invite.GetProperty("id").GetString()}/answer",
            new AnswerInviteInput(true), ComponentTestJson.Options));
    }

    /// <summary>
    /// A family that personalized its budget: 5 own expense categories with 4 subcategories each, 3 more payment methods,
    /// a third member and 2 invites still pending — everything the Account aggregate auto-includes.
    /// </summary>
    private async Task RichClassificationAsync(HttpClient owner, Guid accountId)
    {
        for (var c = 1; c <= 5; c++)
        {
            var category = await DataIdAsync(await owner.PostAsJsonAsync($"v1/account/{accountId}/category",
                new CreateCategoryInput { Name = $"Própria {c}", TypeId = MovementType.MoneySpending.Key }, ComponentTestJson.Options));
            for (var s = 1; s <= 4; s++)
            {
                await EnsureAsync(await owner.PostAsJsonAsync($"v1/account/{accountId}/sub-category",
                    new CreateSubCategoryInput { Name = $"Própria {c}.{s}", CategoryId = Guid.Parse(category) }, ComponentTestJson.Options));
            }
        }

        foreach (var (name, kind) in new[] { ("Dinheiro", PaymentMethodKind.Cash), ("Boleto", PaymentMethodKind.Boleto), ("TED", PaymentMethodKind.Transfer) })
        {
            await EnsureAsync(await owner.PostAsJsonAsync($"v1/account/{accountId}/payment-method",
                new CreatePaymentMethodInput { Name = name, Kind = (int)kind }, ComponentTestJson.Options));
        }

        await AddMemberAsync(owner, accountId, Teen, PermissionType.Viewer);
        for (var i = 0; i < 2; i++)
        {
            await EnsureAsync(await owner.PostAsJsonAsync($"v1/account/{accountId}/invites", new InviteInput(null, Guid.NewGuid(), PermissionType.Viewer.Key),
                ComponentTestJson.Options));
        }
    }

    // ==============================|| MOVEMENTS ||============================== //

    private enum Kind
    {
        Income,
        Expense,
        Split,
        Card,
        InvoicePayment,
    }

    private sealed record Spec(Kind Kind, DateTime Date, string Name, decimal Value, Guid PaymentMethodId, Guid[] SubCategories, decimal[] Parts,
        bool Planned, bool Deleted, DateTime CreatedAt, Guid CreatedBy, Guid? InvoiceCard, InvoicePeriod.Invoice? Invoice, bool Recurring);

    private async Task<(int Movements, int Lines, int Deleted, int Planned, int Purchases, int Payments, int Splits)> MovementsAsync(Guid accountId)
    {
        List<Guid> expenseSubs, incomeSubs, others;
        List<(Guid Id, int Closing, int Due)> cards;
        Guid invoicePayment;
        await using (var context = new AccountsContext(BenchDatabase.Options()))
        {
            var account = await context.Account.AsNoTracking().SingleAsync(a => a.Id == AccountId.Load(accountId));
            var subs = account.SubCategories.Where(s => s.SubCategory is { IsDeleted: false }).Select(s => s.RequiredSubCategory).ToList();
            expenseSubs = subs.Where(s => s.Type == MovementType.MoneySpending).Select(s => s.Id.Value).ToList();
            incomeSubs = subs.Where(s => s.Type == MovementType.MoneyDeposit).Select(s => s.Id.Value).ToList();
            var methods = account.PaymentMethods.Where(p => p.IsActive).Select(p => p.RequiredPaymentMethod).ToList();
            cards = methods.Where(p => p.Kind == PaymentMethodKind.Credit).Select(p => (p.Id.Value, p.ClosingDay!.Value, p.DueDay!.Value)).ToList();
            invoicePayment = methods.Single(p => p.Kind == PaymentMethodKind.InvoicePayment).Id.Value;
            others = methods.Where(p => p.Kind is PaymentMethodKind.Debit or PaymentMethodKind.Pix or PaymentMethodKind.Boleto)
                .Select(p => p.Id.Value).ToList();
        }

        var specs = Generate(expenseSubs, incomeSubs, others, cards, invoicePayment);

        // write with the domain factory, 1 000 per context (each chunk reloads the account and its classification)
        foreach (var chunk in specs.Chunk(1000))
        {
            await using var context = new AccountsContext(BenchDatabase.Options());
            context.ChangeTracker.AutoDetectChangesEnabled = false;
            var account = await context.Account.SingleAsync(a => a.Id == AccountId.Load(accountId));
            var subs = account.SubCategories.Where(s => s.SubCategory is not null).ToDictionary(s => s.SubCategoryId.Value, s => s.RequiredSubCategory);
            var methods = account.PaymentMethods.ToDictionary(p => p.PaymentMethodId.Value, p => p.RequiredPaymentMethod);
            foreach (var spec in chunk)
            {
                var movement = Create(spec, account, subs, methods);
                _ = context.Add(movement);
            }

            context.ChangeTracker.DetectChanges();
            _ = await context.SaveChangesAsync();
        }

        return (specs.Count, specs.Sum(s => s.Kind == Kind.Split ? s.SubCategories.Length : 0), specs.Count(s => s.Deleted),
            specs.Count(s => s.Planned), specs.Count(s => s.Kind == Kind.Card), specs.Count(s => s.Kind == Kind.InvoicePayment),
            specs.Count(s => s.Kind == Kind.Split));
    }

    private static FinancialMovement Create(Spec spec, Account account, Dictionary<Guid, SubCategory> subs, Dictionary<Guid, PaymentMethod> methods)
    {
        var status = spec.Planned ? MovementStatus.Expected : MovementStatus.Accomplished;
        var details = spec.Kind switch
        {
            Kind.Split => new MovementDetails(spec.Date, spec.Name, null, spec.Value, methods[spec.PaymentMethodId], status,
                Lines: spec.SubCategories.Select((s, i) => new MovementLineValues(subs[s], spec.Parts[i])).ToList()),
            Kind.InvoicePayment => new MovementDetails(spec.Date, spec.Name, null, spec.Value, methods[spec.PaymentMethodId], status,
                Invoice: spec.Invoice, InvoiceCard: methods[spec.InvoiceCard!.Value]),
            _ => new MovementDetails(spec.Date, spec.Name, null, spec.Value, methods[spec.PaymentMethodId], status, subs[spec.SubCategories[0]],
                RecurrenceId: spec.Recurring ? Guid.NewGuid() : null),
        };
        var (result, movement) = FinancialMovement.Create(FinancialMovementId.New(), details, account, spec.CreatedBy, spec.CreatedAt,
            spec.Recurring ? MovementOrigin.Recurrence : MovementOrigin.Manual);
        if (movement is null)
        {
            throw new InvalidOperationException($"Invalid synthetic movement {spec}: {string.Join(", ", result.Errors.Select(e => e.ToString()))}");
        }

        if (spec.Deleted)
        {
            _ = movement.Delete(spec.CreatedBy, spec.CreatedAt.AddDays(1) < DateTime.UtcNow ? spec.CreatedAt.AddDays(1) : DateTime.UtcNow);
        }

        return movement;
    }

    /// <summary>
    /// <paramref name="months"/> months up to the current one with <paramref name="perMonth"/> movements each, plus two future
    /// months of planned recurrences (a quarter of the volume). Per month: ~5 % income (two salaries), ~45 % card purchases on
    /// three cards, the rest debit/Pix/boleto expenses (8 % of them split in 2–3 lines), one invoice payment per card and
    /// invoice, 3 % deleted, past planned items mostly realized.
    /// </summary>
    private List<Spec> Generate(List<Guid> expenseSubs, List<Guid> incomeSubs, List<Guid> others, List<(Guid Id, int Closing, int Due)> cards,
        Guid invoicePayment)
    {
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var current = new DateOnly(today.Year, today.Month, 1);
        var specs = new List<Spec>();
        Guid Author() => _random.Next(3) == 0 ? Partner.Id : Owner.Id;

        DateTime At(DateOnly day) => day.ToDateTime(new TimeOnly(8 + _random.Next(12), _random.Next(60)), DateTimeKind.Utc);

        (DateTime Created, bool Planned) Timing(DateTime date, bool realizeIfPast)
        {
            if (DateOnly.FromDateTime(date) > today)
            {
                return (now.AddDays(-_random.Next(1, 25)), true);
            }

            var created = date.AddHours(_random.Next(0, 36));
            return (created > now ? now : created, !realizeIfPast);
        }

        for (var offset = -(months - 1); offset <= 2; offset++)
        {
            var month = current.AddMonths(offset);
            var days = DateTime.DaysInMonth(month.Year, month.Month);
            DateOnly Day(int d) => new(month.Year, month.Month, Math.Min(d, days));

            if (offset > 0)
            {
                // future months: planned recurrences only
                for (var i = 0; i < perMonth / 4; i++)
                {
                    var income = i % 7 == 0;
                    var date = At(Day(1 + _random.Next(days)));
                    var sub = income ? Pick(incomeSubs) : Pick(expenseSubs);
                    specs.Add(new Spec(income ? Kind.Income : Kind.Expense, date, Label(income ? "RECEITA" : "CONTA", i), Money(income ? 300 : 40, income ? 3000 : 600),
                        Pick(others), [sub], [], true, false, now.AddDays(-_random.Next(1, 25)), Author(), null, null, true));
                }

                continue;
            }

            var incomes = Math.Max(2, perMonth * 5 / 100);
            var invoicePayments = cards.Count;
            var rest = perMonth - incomes - invoicePayments;
            var cardPurchases = rest * 45 / 100;
            var expenses = rest - cardPurchases;

            for (var i = 0; i < incomes; i++)
            {
                var salary = i < 2;
                var date = At(salary ? Day(5) : Day(1 + _random.Next(days)));
                var (created, planned) = Timing(date, _random.Next(100) >= 3);
                specs.Add(new Spec(Kind.Income, date, salary ? "SALARIO" : Label("PIX RECEBIDO", i), salary ? Money(4000, 9000) : Money(50, 800),
                    Pick(others), [Pick(incomeSubs)], [], planned, false, created, salary ? (i == 0 ? Owner.Id : Partner.Id) : Author(), null, null,
                    salary));
            }

            for (var i = 0; i < expenses; i++)
            {
                var date = At(Day(1 + _random.Next(days)));
                var (created, planned) = Timing(date, _random.Next(100) >= 3);
                var deleted = _random.Next(100) < 3;
                if (_random.Next(100) < 8)
                {
                    var count = 2 + _random.Next(2);
                    var parts = Enumerable.Range(0, count).Select(_ => Money(10, 200)).ToArray();
                    var subs = Enumerable.Range(0, count).Select(_ => Pick(expenseSubs)).ToArray();
                    specs.Add(new Spec(Kind.Split, date, Label("COMPRA DIVIDIDA", i), parts.Sum(), Pick(others), subs, parts, planned, deleted, created,
                        Author(), null, null, false));
                }
                else
                {
                    specs.Add(new Spec(Kind.Expense, date, Label("DESPESA", i), Money(5, 450), Pick(others), [Pick(expenseSubs)], [], planned, deleted,
                        created, Author(), null, null, false));
                }
            }

            for (var i = 0; i < cardPurchases; i++)
            {
                // card purchases are only written up to today (the domain realizes them on their date)
                var last = offset == 0 ? today.Day : days;
                var date = At(Day(1 + _random.Next(last)));
                var (created, _) = Timing(date, true);
                specs.Add(new Spec(Kind.Card, date, Label("COMPRA CARTAO", i), Money(8, 600), cards[i % cards.Count].Id, [Pick(expenseSubs)], [], false,
                    _random.Next(100) < 3, created, Author(), null, null, false));
            }
        }

        // one invoice payment per card and invoice, on its due date, for the realized purchases of that invoice
        var purchasesByInvoice = specs.Where(s => s is { Kind: Kind.Card, Deleted: false })
            .GroupBy(s =>
            {
                var card = cards.Single(c => c.Id == s.PaymentMethodId);
                return (card.Id, Invoice: InvoicePeriod.ForPurchase(s.Date, card.Closing));
            })
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Value));
        foreach (var ((cardId, invoice), total) in purchasesByInvoice)
        {
            var card = cards.Single(c => c.Id == cardId);
            var due = InvoicePeriod.DueDate(invoice.Year, invoice.Month, card.Closing, card.Due);
            if (due > today.AddDays(35))
            {
                continue;
            }

            var date = At(due);
            var (created, planned) = Timing(date, true);
            specs.Add(new Spec(Kind.InvoicePayment, date, "PAGAMENTO FATURA", total, invoicePayment, [], [], planned, false, created, Owner.Id, cardId,
                invoice, false));
        }

        return specs;
    }

    private Guid Pick(List<Guid> items) => items[_random.Next(items.Count)];

    private decimal Money(int min, int max) => Math.Round(min + ((decimal)_random.NextDouble() * (max - min)), 2);

    private string Label(string prefix, int i) => $"{prefix} {i.ToString(CultureInfo.InvariantCulture)}-{_random.Next(1000).ToString(CultureInfo.InvariantCulture)}";

    // ==============================|| ANNUAL BUDGETS ||============================== //

    /// <summary>An annual budget for the current and the previous year (25 expense subcategories, 12 amounts each).</summary>
    private async Task BudgetsAsync(HttpClient owner, Guid accountId)
    {
        await using var context = new AccountsContext(BenchDatabase.Options());
        var account = await context.Account.AsNoTracking().SingleAsync(a => a.Id == AccountId.Load(accountId));
        var subs = account.SubCategories.Where(s => s.SubCategory is { IsDeleted: false } sub && sub.Type == MovementType.MoneySpending)
            .Select(s => s.SubCategoryId.Value).Take(25).ToList();
        var year = DateTime.UtcNow.Year;
        foreach (var y in new[] { year - 1, year })
        {
            await EnsureAsync(await owner.PutAsJsonAsync($"v1/account/{accountId}/budget/{y}", new SaveAnnualBudgetInput
            {
                Version = 0,
                Lines = subs.Select(s => new AnnualBudgetLineInput(s, Enumerable.Range(0, 12).Select(_ => Money(100, 1500)).ToArray())).ToList(),
            }, ComponentTestJson.Options));
        }
    }

    // ==============================|| HTTP ||============================== //

    private static async Task EnsureAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {(int)response.StatusCode} " +
                                                await response.Content.ReadAsStringAsync());
        }
    }

    private static async Task<string> DataIdAsync(HttpResponseMessage response)
    {
        await EnsureAsync(response);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("data").GetProperty("id").GetString()!;
    }
}
