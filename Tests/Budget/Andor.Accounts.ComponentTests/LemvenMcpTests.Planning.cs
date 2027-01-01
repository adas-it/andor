using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Accounts.Infrastructure;
using Andor.Authentication.Jwt;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Tasks, assets, projects, investments, repetition and budget through MCP. Tasks, Assets and Goals are a fake HTTP server.</summary>
public sealed partial class LemvenMcpTests
{
    private const string NoAccessAnswer = """{"error":"not_found_or_no_access"}""";

    private readonly FakeModules _modules = new();

    private static readonly Guid Subject = Guid.Parse("0f3c1f0e-5a35-4d1c-9d0a-6f6b6a3c0001");

    private static void AsPlanner(HttpClient client, bool canWrite = false)
    {
        client.DefaultRequestHeaders.Add(TestAuthHeaders.Audiences, McpTokens.Audience);
        client.DefaultRequestHeaders.Add(TestAuthHeaders.Scopes,
            $"{McpTokens.Scope} {McpTokens.PlanningScope}{(canWrite ? $" {McpTokens.WriteScope}" : string.Empty)}");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer of-the-person");
    }

    private async Task<(string AccountId, HttpClient Owner)> PlannerAsync(bool canWrite = false)
    {
        _factory.TestServices = services => services.AddHttpClient(PlanningModules.ClientName).ConfigurePrimaryHttpMessageHandler(() => _modules);
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        AsPlanner(owner, canWrite);
        return (accountId.ToString(), owner);
    }

    [Fact]
    public async Task WithoutThePlanningScope_TheConnectionHasToBeMadeAgain_AndNothingIsCalled()
    {
        _factory.TestServices = services => services.AddHttpClient(PlanningModules.ClientName).ConfigurePrimaryHttpMessageHandler(() => _modules);
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        AsMcpToken(owner, canWrite: true);
        var account_id = accountId.ToString();

        foreach (var (tool, arguments) in new (string, object)[]
        {
            ("list_tasks", new { account_id }),
            ("get_tax_summary", new { account_id }),
            ("create_task", new { account_id, title = "x" }),
            ("list_repeating_payments", new { account_id, year = 2026 }),
            ("set_movement_repeat", new { account_id, movement_id = Subject, unit = "none" }),
            ("set_budget_line", new { account_id, year = 2026, subcategory_id = Subject, opening_reserve = 1 }),
        })
        {
            (await CallAsync(owner, tool, arguments)).Should().Contain("connection_without_planning", tool);
        }

        _modules.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task AReadOnlyConnection_AViewer_AndAnotherAccount_CannotChangeAnything()
    {
        var (account_id, owner) = await PlannerAsync();
        var (viewer, _) = await new AccountsTestApi(_factory).AddMemberAsync(owner, Guid.Parse(account_id), PermissionType.Viewer);
        var (otherId, _, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        AsPlanner(viewer, canWrite: true);

        foreach (var (tool, arguments) in new (string, Func<string, object>)[]
        {
            ("create_task", id => new { account_id = id, title = "x" }),
            ("complete_task", id => new { account_id = id, task_id = Subject }),
            ("create_asset", id => new { account_id = id, name = "x", type = "person" }),
            ("update_asset_value", id => new { account_id = id, asset_id = Subject, value = 1 }),
            ("create_project", id => new { account_id = id, name = "x" }),
            ("set_movement_repeat", id => new { account_id = id, movement_id = Subject, unit = "none" }),
            ("set_budget_line", id => new { account_id = id, year = DateTime.UtcNow.Year, subcategory_id = Subject, opening_reserve = 1 }),
        })
        {
            (await CallAsync(owner, tool, arguments(account_id))).Should().Contain("read_only_connection", tool);
            (await CallAsync(viewer, tool, arguments(account_id))).Should().Be(NoAccessAnswer, tool);
            (await CallAsync(viewer, tool, arguments(otherId.ToString()))).Should().Be(NoAccessAnswer, tool);
        }

        foreach (var tool in new[] { "list_tasks", "list_investments", "get_tax_summary", "list_assets", "list_projects" })
        {
            (await CallAsync(owner, tool, new { account_id = otherId.ToString() })).Should().Be(NoAccessAnswer, tool);
        }

        _modules.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task ListTasks_AsksTasksAsThePerson_AndKeepsTheOpenOnes()
    {
        var (account_id, owner) = await PlannerAsync();
        _modules.Answer("GET", "tasks", new
        {
            overdueCount = 1, next30DaysCount = 0, laterCount = 0, doneCount = 1,
            items = new object[]
            {
                new { id = Subject, title = "Pay the tax", bucket = 1, repeat = 2, dueDate = "2026-05-01", expectedAmount = 90.5, goalId = Subject },
                new { id = Guid.NewGuid(), title = "Finished", bucket = 4, doneAt = "2026-05-02T00:00:00Z" },
            },
        });

        var open = JsonNode.Parse(await CallAsync(owner, "list_tasks", new { account_id, project_id = Subject }))!;
        var done = await CallAsync(owner, "list_tasks", new { account_id, status = "done" });
        var wrong = await CallAsync(owner, "list_tasks", new { account_id, status = "whenever" });

        var task = open["items"]!.AsArray().Single()!;
        task["status"]!.GetValue<string>().Should().Be("overdue");
        task["repeat"]!.GetValue<string>().Should().Be("yearly");
        task["projectId"]!.GetValue<string>().Should().Be(Subject.ToString());
        done.Should().Contain("Finished").And.NotContain("Pay the tax");
        wrong.Should().Contain("invalid_status");
        _modules.Requests[0].Should().Be($"GET /tasks/v1/account/{account_id}/tasks?goalId={Subject}  [Bearer of-the-person]");
    }

    [Fact]
    public async Task CreateTask_AndCompleteIt_WithWhatWasPaid()
    {
        var (account_id, owner) = await PlannerAsync(canWrite: true);
        var task = new { id = Subject, title = "Insurance", bucket = 2, repeat = 2 };
        _modules.Answer("POST", "tasks", task, "The planned movement could not be created.");
        _modules.Answer("POST", $"tasks/{Subject}/pay", new { task, nextTask = task });
        _modules.Answer("POST", $"tasks/{Subject}/complete", task);

        var created = await CallAsync(owner, "create_task", new
        {
            account_id, title = "Insurance", due_date = "2026-06-01", expected_amount = 300, subcategory_id = Subject, repeat = "yearly",
        });
        var halfCost = await CallAsync(owner, "create_task", new { account_id, title = "x", expected_amount = 300 });
        var noDate = await CallAsync(owner, "create_task", new { account_id, title = "x", repeat = "monthly" });
        var half = await CallAsync(owner, "complete_task", new { account_id, task_id = Subject, amount = 280 });
        var paid = await CallAsync(owner, "complete_task", new { account_id, task_id = Subject, amount = 280, paid_on = "2026-05-30" });
        var done = await CallAsync(owner, "complete_task", new { account_id, task_id = Subject });

        created.Should().Contain("\"ok\":true").And.Contain("could not be created");
        halfCost.Should().Contain("amount_and_subcategory_go_together");
        noDate.Should().Contain("invalid_arguments");
        half.Should().Contain("amount_and_paid_on_go_together");
        paid.Should().Contain("\"next\":{");
        done.Should().Contain("\"ok\":true");
        _modules.Requests.Should().HaveCount(3);
        _modules.Requests[0].Should().Contain("\"dueDate\":\"2026-06-01\"").And.Contain("\"repeat\":2").And.Contain("\"expectedAmount\":300");
        _modules.Requests[1].Should().Contain("{\"amount\":280,\"date\":\"2026-05-30\"}");
    }

    [Fact]
    public async Task CreateTask_WithAReminder_SendsIt_AndSaysWhenItsMomentHasPassed()
    {
        var (account_id, owner) = await PlannerAsync(canWrite: true);
        var reminder = new { daysBefore = 3, time = "09:00:00", timeZone = "Europe/Lisbon", text = "Pay it" };
        _modules.Answer("POST", "tasks", new { id = Subject, title = "Insurance", reminder, remindAtUtc = "2027-05-29T08:00:00Z" });
        var arguments = new { account_id, title = "Insurance", due_date = "2027-06-01", remind_at = "09:00", remind_days_before = 3, time_zone = "Europe/Lisbon", remind_text = "Pay it" };

        var created = JsonNode.Parse(await CallAsync(owner, "create_task", arguments))!["saved"]!;
        _modules.Answer("POST", "tasks", new { id = Subject, title = "Insurance", reminder });
        var late = await CallAsync(owner, "create_task", arguments);
        var sent = _modules.Requests.Count;
        var wrong = new[]
        {
            await CallAsync(owner, "create_task", new { account_id, title = "x", remind_at = "09:00", time_zone = "Europe/Lisbon" }),
            await CallAsync(owner, "create_task", new { account_id, title = "x", due_date = "2027-06-01", remind_at = "09:00" }),
            await CallAsync(owner, "create_task", new { account_id, title = "x", due_date = "2027-06-01", remind_at = "9 am", time_zone = "Europe/Lisbon" }),
            await CallAsync(owner, "create_task", new { account_id, title = "x", due_date = "2027-06-01", remind_days_before = 3 }),
        };

        _modules.Requests[0].Should().Contain("\"reminder\":{\"daysBefore\":3,\"time\":\"09:00:00\",\"timeZone\":\"Europe/Lisbon\",\"text\":\"Pay it\"}");
        created["task"]!["reminder"]!["nextAtUtc"]!.GetValue<string>().Should().StartWith("2027-05-29T08:00:00");
        created["reminderWarning"].Should().BeNull();
        late.Should().Contain("no reminder will be sent");
        wrong.Should().OnlyContain(w => w.Contains("invalid_reminder"));
        _modules.Requests.Should().HaveCount(sent);
    }

    [Fact]
    public async Task TheAnswersOfTheOtherServices_AreTold_WithoutInventingASuccess()
    {
        var (account_id, owner) = await PlannerAsync(canWrite: true);
        _modules.Status = HttpStatusCode.ServiceUnavailable;
        var reading = await CallAsync(owner, "list_assets", new { account_id });
        var changing = await CallAsync(owner, "create_project", new { account_id, name = "Trip" });
        _modules.Status = HttpStatusCode.NotFound;
        var missing = await CallAsync(owner, "get_project", new { account_id, project_id = Subject });
        _modules.Status = HttpStatusCode.BadRequest;
        var refused = await CallAsync(owner, "create_project", new { account_id, name = "Trip" });
        _modules.Status = HttpStatusCode.Forbidden;
        var forbidden = await CallAsync(owner, "list_investments", new { account_id });

        reading.Should().Contain("temporarily_unavailable");
        changing.Should().Contain("no_answer").And.Contain("may have been saved or not");
        missing.Should().Contain("not_found");
        refused.Should().Contain("\"ok\":false").And.Contain("Refused by the service");
        forbidden.Should().Be(NoAccessAnswer);
        // a change is never sent twice
        _modules.Requests.Count(r => r.StartsWith("POST", StringComparison.Ordinal)).Should().Be(2);
    }

    [Fact]
    public async Task Assets_AreCreated_AndTheirValueGoesToTheRightPlace()
    {
        var (account_id, owner) = await PlannerAsync(canWrite: true);
        var house = Guid.NewGuid();
        _modules.Answer("GET", "assets", new { totalGross = 10, totalDebt = 0, totalNet = 10, items = new[] { new { id = house, name = "House", type = 2, estimatedValue = 10 } } });
        _modules.Answer("GET", $"assets/{house}", new { id = house, name = "House", type = 2 });
        _modules.Answer("GET", $"assets/{Subject}", new { id = Subject, name = "Broker", type = 1 });
        _modules.Answer("POST", "assets", new { id = house, name = "House", type = 2 });
        _modules.Answer("POST", $"assets/{house}/valuations", new { id = house, name = "House", type = 2, estimatedValue = 12 });
        _modules.Answer("POST", $"brokers/{Subject}/balance", new { id = Subject, name = "Broker", currency = "EUR", currentBalance = 50 });

        var list = await CallAsync(owner, "list_assets", new { account_id });
        var created = await CallAsync(owner, "create_asset", new { account_id, name = "House", type = "real_estate", value = 10 });
        var worthy = await CallAsync(owner, "create_asset", new { account_id, name = "Rex", type = "pet", value = 10 });
        var valueless = await CallAsync(owner, "create_asset", new { account_id, name = "Car", type = "vehicle" });
        var valued = await CallAsync(owner, "update_asset_value", new { account_id, asset_id = house, value = 12, date = "2026-02-01" });
        var balance = await CallAsync(owner, "update_asset_value", new { account_id, asset_id = Subject, value = 50, date = "2026-02-01" });
        var negative = await CallAsync(owner, "update_asset_value", new { account_id, asset_id = Subject, value = -1 });

        list.Should().Contain("\"type\":\"real_estate\"");
        created.Should().Contain("\"ok\":true");
        worthy.Should().Contain("people_and_pets_have_no_value");
        valueless.Should().Contain("value_is_missing");
        valued.Should().Contain("\"value\":12");
        balance.Should().Contain("\"balance\":50");
        negative.Should().Contain("invalid_arguments");
        _modules.Requests.Should().Contain(r => r.Contains($"brokers/{Subject}/balance") && r.Contains("\"newBalance\":50"))
            .And.Contain(r => r.Contains($"assets/{house}/valuations") && r.Contains("\"value\":12"));
    }

    [Fact]
    public async Task InvestmentsAndTheTaxSummary_AreShown_WithTheirWarnings()
    {
        var (account_id, owner) = await PlannerAsync();
        var broker = new
        {
            id = Subject, name = "Broker", currency = "EUR", currentBalance = 100, parts = new[] { new { name = "Trip", kind = 2, value = 40, subjectType = 2, subjectId = Subject } },
            holdings = new[] { new { ticker = "AAA", name = "Fund", classKey = "etf", quantity = 3, currentValue = 60 } },
        };
        _modules.Answer("GET", "brokers", new[] { broker });
        _modules.Answer("GET", $"brokers/{Subject}", broker);
        _modules.Answer("GET", $"brokers/{Subject}/results", new { years = new[] { new { year = 2025, dividends = 7 } } });
        _modules.Answer("GET", "tax-summary", new
        {
            year = 2025, years = new[] { 2025 },
            brokers = new[]
            {
                new
                {
                    name = "Broker", currency = "EUR", supported = true,
                    sales = new object[]
                    {
                        new { ticker = "AAA", name = "Fund", saleValue = 20, gain = 5, warnings = Array.Empty<string>() },
                        new { ticker = "BBB", name = "Share", saleValue = 30, warnings = new[] { "missing_purchase" } },
                    },
                    dividends = new[] { new { ticker = "AAA", net = 7, warnings = Array.Empty<string>() } },
                },
            },
        });

        var list = await CallAsync(owner, "list_investments", new { account_id });
        var detail = await CallAsync(owner, "get_investment", new { account_id, investment_id = Subject });
        var tax = JsonNode.Parse(await CallAsync(owner, "get_tax_summary", new { account_id, year = 2025 }))!;

        list.Should().Contain("\"kind\":\"for_asset_or_project\"").And.Contain($"\"projectId\":\"{Subject}\"");
        detail.Should().Contain("AAA").And.Contain("\"dividends\":7");
        tax["official"]!.GetValue<bool>().Should().BeFalse();
        var totals = tax["brokers"]![0]!["totals"]!;
        totals["sales"]!.GetValue<decimal>().Should().Be(50m);
        totals["knownGain"]!.GetValue<decimal>().Should().Be(5m);
        totals["salesWithoutGain"]!.GetValue<int>().Should().Be(1);
        tax.ToJsonString().Should().Contain("missing_purchase");
    }

    [Fact]
    public async Task Projects_AreShownWithTheirCosts_AndCreated()
    {
        var (account_id, owner) = await PlannerAsync(canWrite: true);
        var trip = new { id = Subject, name = "Trip", kind = 3, targetAmount = 1000, paceStatus = 1, progressAvailable = true };
        _modules.Answer("GET", "goals", new { activeCount = 1, completedCount = 0, items = new[] { trip } });
        _modules.Answer("GET", "plan/summaries", new[] { new { subjectId = Subject, total = 900, paid = 200, toPay = 700, missing = 100, saved = new { onAccount = 500, linkedParts = 100 } } });
        _modules.Answer("GET", $"goals/{Subject}", new { goal = trip, movements = new[] { new { id = Subject, description = "Flights", value = 200, date = "2026-01-10" } } });
        _modules.Answer("POST", "goals", trip);

        var list = await CallAsync(owner, "list_projects", new { account_id });
        var detail = await CallAsync(owner, "get_project", new { account_id, project_id = Subject });
        var created = await CallAsync(owner, "create_project", new { account_id, name = "Trip", target_amount = 1000, deadline = "2026-08-01", people = 2 });
        var wrong = await CallAsync(owner, "create_project", new { account_id, name = "Trip", kind = "party" });

        list.Should().Contain("\"saved\":600").And.Contain("\"missing\":100");
        detail.Should().Contain("Flights");
        created.Should().Contain("\"kind\":\"project\"");
        wrong.Should().Contain("invalid_arguments");
        _modules.Requests[^1].Should().Contain("\"kind\":3").And.Contain("\"deadline\":\"2026-08-01\"").And.Contain("\"people\":2");
    }

    [Fact]
    public async Task AMovementRepeats_ChangesItsRule_AndStops()
    {
        await _factory.PublishPlansAsync(1, FreePlan);
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var home = await CreateCategoryAsync(owner, accountId, "Home");
        var water = await CreateSubCategoryAsync(owner, accountId, home.Id, "Water");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Checking", Kind = 6 });
        var added = await ReadAsync<FinancialMovementOutput>(await AddMovementAsync(owner, accountId, water.Id, debit.Id, 60m));
        AsPlanner(owner, canWrite: true);
        var account_id = accountId.ToString();
        var movement_id = added.Id.ToString();
        var year = DateTime.UtcNow.Year;

        var none = await CallAsync(owner, "set_movement_repeat", new { account_id, movement_id, unit = "week" });
        var started = await CallAsync(owner, "set_movement_repeat", new { account_id, movement_id, unit = "month", every = 2 });
        var payments = JsonNode.Parse(await CallAsync(owner, "list_repeating_payments", new { account_id, year }))!;
        var monthly = await CallAsync(owner, "set_movement_repeat", new { account_id, movement_id, unit = "month" });
        var stopped = await CallAsync(owner, "set_movement_repeat", new { account_id, movement_id, unit = "none" });
        var after = await CallAsync(owner, "list_repeating_payments", new { account_id, year = year + 1 });

        none.Should().Contain("\"ok\":false");
        started.Should().Contain("\"repeats\":true").And.Contain("\"every\":2");
        var line = payments["subcategories"]!.AsArray().Single()!;
        line["subcategory"]!.GetValue<string>().Should().Be("Water");
        line["notMonthly"]!.GetValue<bool>().Should().BeTrue();
        monthly.Should().Contain("\"every\":1");
        stopped.Should().Contain("\"ok\":true").And.Contain("\"repeats\":false");
        JsonNode.Parse(after)!["subcategories"]!.AsArray().Should().BeEmpty();
    }

    [Fact]
    public async Task ABudgetLineChanges_AndTheOthersStay()
    {
        await _factory.PublishPlansAsync(1, FreePlan with
        {
            Limits = new Dictionary<string, long?>(FreePlan.Limits) { [Andor.Authorizations.Domain.Entitlements.EntitlementCatalog.Limits.HistoryMonths] = null },
        });
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var home = await CreateCategoryAsync(owner, accountId, "Home");
        var water = await CreateSubCategoryAsync(owner, accountId, home.Id, "Water");
        var condo = await CreateSubCategoryAsync(owner, accountId, home.Id, "Condominium");
        AsPlanner(owner, canWrite: true);
        var account_id = accountId.ToString();
        var year = DateTime.UtcNow.Year;

        var first = await CallAsync(owner, "set_budget_line", new { account_id, year, subcategory_id = condo.Id, amount = 40, months = new[] { 1, 2, 3 }, opening_reserve = 15 });
        var second = await CallAsync(owner, "set_budget_line", new { account_id, year, subcategory_id = water.Id, amount = 30, months = new[] { 12 } });
        var reserve = await CallAsync(owner, "set_budget_line", new { account_id, year, subcategory_id = water.Id, opening_reserve = 5 });
        var again = JsonNode.Parse(await CallAsync(owner, "set_budget_line", new { account_id, year, subcategory_id = condo.Id, amount = 50, months = new[] { 3 } }))!;
        var noMonths = await CallAsync(owner, "set_budget_line", new { account_id, year, subcategory_id = condo.Id, amount = 50 });
        var nothing = await CallAsync(owner, "set_budget_line", new { account_id, year, subcategory_id = condo.Id });
        var unknown = await CallAsync(owner, "set_budget_line", new { account_id, year, subcategory_id = Subject, amount = 50, months = new[] { 1 } });

        first.Should().Contain("\"ok\":true").And.Contain("\"openingReserve\":15");
        second.Should().Contain("\"ok\":true");
        JsonNode.Parse(reserve)!["planned"]!.AsArray()[11]!.GetValue<decimal>().Should().Be(30m);
        again["planned"]!.AsArray().Take(4).Select(a => a!.GetValue<decimal>()).Should().Equal(40m, 40m, 50m, 0m);
        again["openingReserve"]!.GetValue<decimal>().Should().Be(15m);
        noMonths.Should().Contain("invalid_arguments");
        nothing.Should().Contain("nothing_to_change");
        unknown.Should().Contain("\"ok\":false");
    }

    /// <summary>Tasks, Assets and Goals: answers by method and path, and keeps what was asked.</summary>
    private sealed class FakeModules : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _answers = [];

        public List<string> Requests { get; } = [];

        public HttpStatusCode? Status { get; set; }

        public void Answer(string method, string path, object data, string? warning = null)
            => _answers[$"{method} {path}"] = JsonSerializer.Serialize(new
            {
                data,
                errors = Array.Empty<object>(),
                warnings = warning is null ? [] : new[] { new { code = 1, message = warning } },
            });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var uri = request.RequestUri!;
            var service = uri.Host.Split('-')[0];
            lock (Requests)
            {
                Requests.Add($"{request.Method} /{service}{uri.PathAndQuery} {body} [{request.Headers.Authorization}]");
            }

            var path = uri.AbsolutePath.Split('/', 5)[4];
            var known = _answers.GetValueOrDefault($"{request.Method} {path}");
            var json = Status is null && known is not null ? known : """{"errors":[{"code":1,"message":"Refused by the service"}]}""";
            return new HttpResponseMessage(Status ?? (known is null ? HttpStatusCode.NotFound : HttpStatusCode.OK))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }
    }
}
