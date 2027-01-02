using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Andor.Authentication.Jwt;
using Andor.Accounts.Contracts;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Accounts.Contracts.Categories;
using Andor.Accounts.Contracts.FinancialMovements.Response;
using Andor.Accounts.Contracts.PaymentMethods;
using Andor.Accounts.Contracts.SubCategories;
using Andor.Accounts.Domain.MovementTypes;
using Andor.Accounts.Domain.PaymentMethods;
using Andor.Accounts.Domain.PermissionTypes;
using Andor.Authorizations.Domain.Permissions;
using Andor.ComponentTests.Common;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using static Andor.Accounts.ComponentTests.AccountsTestApi;

namespace Andor.Accounts.ComponentTests;

/// <summary>Lemven's MCP server: what Claude reads with the token the person allowed.</summary>
public sealed partial class LemvenMcpTests : IAsyncDisposable
{
    private readonly AccountsApiFactory _factory = new();

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static void AsMcpToken(HttpClient client, bool canWrite = false)
    {
        client.DefaultRequestHeaders.Add(TestAuthHeaders.Audiences, McpTokens.Audience);
        client.DefaultRequestHeaders.Add(TestAuthHeaders.Scopes,
            canWrite ? $"{McpTokens.Scope} {McpTokens.WriteScope}" : McpTokens.Scope);
    }

    private static async Task<HttpResponseMessage> RpcAsync(HttpClient client, string method, object? parameters = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "mcp")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params = parameters ?? new { } }),
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        return await client.SendAsync(request);
    }

    /// <summary>The JSON-RPC result, whether it came as JSON or as one server-sent event.</summary>
    private static async Task<JsonNode> ResultAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadAsStringAsync();
        var json = body.TrimStart().StartsWith('{')
            ? body
            : string.Concat(body.Split('\n').Where(l => l.StartsWith("data:", StringComparison.Ordinal)).Select(l => l[5..].Trim()));
        var message = JsonNode.Parse(json)!;
        message["error"].Should().BeNull(json);
        return message["result"]!;
    }

    private static async Task<string> CallAsync(HttpClient client, string tool, object arguments)
    {
        var result = await ResultAsync(await RpcAsync(client, "tools/call", new { name = tool, arguments }));
        return result["content"]![0]!["text"]!.GetValue<string>();
    }

    [Fact]
    public async Task WithTheMcpToken_ClaudeListsTheAccounts_AndReadsOnlyTheOnesOfThePerson()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var (otherId, _, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        AsMcpToken(owner);
        var now = DateTime.UtcNow;

        var tools = await ResultAsync(await RpcAsync(owner, "tools/list"));
        var accounts = await CallAsync(owner, "list_accounts", new { });
        var mine = await CallAsync(owner, "get_month_overview", new { account_id = accountId.ToString(), year = now.Year, month = now.Month });
        var theirs = await CallAsync(owner, "get_month_overview", new { account_id = otherId.ToString(), year = now.Year, month = now.Month });
        var movements = await CallAsync(owner, "list_movements", new { account_id = accountId.ToString(), year = now.Year, month = now.Month });

        tools["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).Should()
            .BeEquivalentTo("list_accounts", "get_month_overview", "list_movements", "get_budget_vs_actual", "list_categories",
                "set_movement_category", "update_movement", "submit_document_reading", "create_movements", "list_document_rules",
                "save_document_rule", "delete_document_rule", "list_tasks", "list_investments", "get_investment", "get_tax_summary",
                "list_assets", "list_projects", "get_project", "create_task", "complete_task", "create_asset", "update_asset_value",
                "create_project", "list_repeating_payments", "set_movement_repeat", "set_budget_line");
        tools["tools"]!.AsArray().Where(t => !t!["annotations"]!["readOnlyHint"]!.GetValue<bool>())
            .Select(t => t!["name"]!.GetValue<string>()).Should().BeEquivalentTo("set_movement_category", "update_movement",
                "submit_document_reading", "create_movements", "save_document_rule", "delete_document_rule", "create_task", "complete_task",
                "create_asset", "update_asset_value", "create_project", "set_movement_repeat", "set_budget_line");
        accounts.Should().Contain(accountId.ToString()).And.NotContain(otherId.ToString());
        mine.Should().Contain("\"balance\"");
        theirs.Should().Be("""{"error":"not_found_or_no_access"}""");
        movements.Should().Contain("\"items\"");
    }

    [Fact]
    public async Task WithTheWriteScope_ClaudeChangesTheCategoryDateAndValue_OfAMovement()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var food = await CreateCategoryAsync(owner, accountId, "Food");
        var market = await CreateSubCategoryAsync(owner, accountId, food.Id, "Market");
        var bakery = await CreateSubCategoryAsync(owner, accountId, food.Id, "Bakery");
        var work = await CreateCategoryAsync(owner, accountId, "Work", MovementType.MoneyDeposit);
        var salary = await CreateSubCategoryAsync(owner, accountId, work.Id, "Wage");
        var cash = await CreatePaymentMethodAsync(owner, accountId,
            new CreatePaymentMethodInput { Name = "Wallet", Kind = (int)PaymentMethodKind.Cash });
        var now = DateTime.UtcNow;
        var added = await ReadAsync<FinancialMovementOutput>(await AddMovementAsync(owner, accountId, market.Id, cash.Id, 10m));
        AsMcpToken(owner, canWrite: true);
        var id = added.Id.ToString();

        var categories = await CallAsync(owner, "list_categories", new { account_id = accountId.ToString() });
        var moved = await CallAsync(owner, "set_movement_category",
            new { account_id = accountId.ToString(), movement_ids = new[] { id }, subcategory_id = bakery.Id });
        var wrongType = await CallAsync(owner, "set_movement_category",
            new { account_id = accountId.ToString(), movement_ids = new[] { id }, subcategory_id = salary.Id });
        var day = new DateTime(now.Year, now.Month, 1).ToString("yyyy-MM-dd");
        var updated = await CallAsync(owner, "update_movement",
            new { account_id = accountId.ToString(), movement_id = id, date = day, value = 12.5m });
        var movements = await CallAsync(owner, "list_movements", new { account_id = accountId.ToString(), year = now.Year, month = now.Month });

        categories.Should().Contain(bakery.Id);
        moved.Should().Contain("\"ok\":true");
        wrongType.Should().Contain("\"ok\":false").And.Contain("same type");
        updated.Should().Contain("\"ok\":true");
        var item = JsonNode.Parse(movements)!["items"]!.AsArray().Single()!;
        item["id"]!.GetValue<string>().Should().Be(id);
        item["subCategory"]!.GetValue<string>().Should().Be("Bakery");
        item["date"]!.GetValue<string>().Should().Be(day);
        item["value"]!.GetValue<decimal>().Should().Be(12.5m);
    }

    [Fact]
    public async Task ADocumentClaudeRead_FollowsTheRules_AndIsSavedOnce()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var home = await CreateCategoryAsync(owner, accountId, "Home");
        var power = await CreateSubCategoryAsync(owner, accountId, home.Id, "Power");
        var gas = await CreateSubCategoryAsync(owner, accountId, home.Id, "Heating");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Direct debit", Kind = 6 });
        AsMcpToken(owner, canWrite: true);
        var account_id = accountId.ToString();
        var reading = new
        {
            documentType = "invoice", issuer = new { name = "Energy Co" }, issueDate = DateTime.UtcNow.ToString("yyyy-MM-dd"), total = 100,
            parts = new[] { new { label = "Electricity", service = "electricity", net = 60, taxes = 15, amount = 75 }, new { label = "Gas", service = "natural_gas", net = 20, taxes = 5, amount = 25 } },
        };

        var rule = await CallAsync(owner, "save_document_rule", new
        {
            account_id, kind = "split_by_service", supplier = "Energy Co",
            parts = new[] { new { match = "electricity", subcategoryId = power.Id }, new { match = "gas", subcategoryId = gas.Id } },
        });
        var missing = await CallAsync(owner, "submit_document_reading", new { account_id, file_name = "bill.pdf", reading });
        var submitted = await CallAsync(owner, "submit_document_reading",
            new { account_id, file_name = "bill.pdf", reading, choices = new { paymentMethodId = debit.Id } });
        var proposal = JsonNode.Parse(submitted)!;
        var ids = new { account_id, reading_id = proposal["reading_id"]!.GetValue<string>(), proposal_id = proposal["proposal_id"]?.GetValue<string>() };
        var created = await CallAsync(owner, "create_movements", ids);
        var again = await CallAsync(owner, "create_movements", ids);
        var rules = await CallAsync(owner, "list_document_rules", new { account_id });
        var ruleId = JsonNode.Parse(rule)!["rule"]!["id"]!.GetValue<string>();
        var deleted = await CallAsync(owner, "delete_document_rule", new { account_id, rule_id = ruleId });

        missing.Should().Contain("\"proposed\":false").And.Contain("payment_method").And.Contain(debit.Id);
        submitted.Should().Contain("Power").And.Contain("Heating");
        created.Should().Contain("\"ok\":true");
        JsonNode.Parse(again)!["movement_ids"]!.ToJsonString().Should().Be(JsonNode.Parse(created)!["movement_ids"]!.ToJsonString());
        rules.Should().Contain("Energy Co");
        deleted.Should().Contain("\"ok\":true");
    }

    [Fact]
    public async Task WithoutTheWriteScope_ClaudeCannotCreate_NorKeepRules()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        AsMcpToken(owner);
        var account_id = accountId.ToString();

        var submitted = await CallAsync(owner, "submit_document_reading", new { account_id, file_name = "x.pdf", reading = new { total = 1 } });
        var rule = await CallAsync(owner, "save_document_rule", new { account_id, kind = "note", text = "x" });

        submitted.Should().Contain("error");
        rule.Should().Contain("error");
        (await CallAsync(owner, "list_document_rules", new { account_id })).Should().Be("[]");
    }

    [Fact]
    public async Task ANewDate_MovesACardPurchaseToTheBillOfThatDate()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var food = await CreateCategoryAsync(owner, accountId, "Food");
        var market = await CreateSubCategoryAsync(owner, accountId, food.Id, "Market");
        var card = await CreatePaymentMethodAsync(owner, accountId,
            new CreatePaymentMethodInput { Name = "Card", Kind = (int)PaymentMethodKind.Credit, ClosingDay = 10, DueDay = 20 });
        var today = DateTime.UtcNow;
        var added = await ReadAsync<FinancialMovementOutput>(
            await AddMovementAsync(owner, accountId, market.Id, card.Id, 10m, new DateTime(today.Year - 1, 3, 5, 12, 0, 0, DateTimeKind.Utc)));
        AsMcpToken(owner, canWrite: true);

        var updated = await CallAsync(owner, "update_movement",
            new { account_id = accountId.ToString(), movement_id = added.Id.ToString(), date = $"{today.Year - 1}-04-15" });
        var movements = await CallAsync(owner, "list_movements", new { account_id = accountId.ToString(), year = today.Year - 1, month = 4 });

        updated.Should().Contain("\"ok\":true");
        JsonNode.Parse(movements)!["items"]!.AsArray().Single()!["bill"]!.GetValue<string>().Should().Be($"{today.Year - 1}-05");
    }

    [Fact]
    public async Task ListCategories_FollowsTheRightToSeeCategories_NotTheOneToSeeTransactions()
    {
        var api = new AccountsTestApi(_factory);
        var (accountId, owner, _) = await api.CreateBudgetAsync();
        var (viewer, _) = await api.AddMemberAsync(owner, accountId, PermissionType.Viewer);
        using var admin = _factory.CreateAuthenticatedClient(new TestUser(Guid.NewGuid(), "Admin"));
        admin.SetTestScopes(Andor.Accounts.RestApi.AccountsPolicies.AdminScope);
        AsMcpToken(viewer);
        var arguments = new { account_id = accountId.ToString() };

        (await admin.PutAsJsonAsync("v1/account-roles/viewer", new Andor.Accounts.Contracts.Entitlements.UpdateAccountRoleInput(["transactions.view"]),
            TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var onlyTransactions = await CallAsync(viewer, "list_categories", arguments);
        (await admin.PutAsJsonAsync("v1/account-roles/viewer", new Andor.Accounts.Contracts.Entitlements.UpdateAccountRoleInput(["categories.view"]),
            TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        var onlyCategories = await CallAsync(viewer, "list_categories", arguments);

        onlyTransactions.Should().Be("""{"error":"not_found_or_no_access"}""");
        onlyCategories.Should().NotBe("""{"error":"not_found_or_no_access"}""");
    }

    [Fact]
    public async Task WithoutTheWriteScope_OrThePermission_NothingChanges()
    {
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var (viewer, _) = await new AccountsTestApi(_factory).AddMemberAsync(owner, accountId, PermissionType.Viewer);
        var arguments = new { account_id = accountId.ToString(), movement_id = Guid.NewGuid().ToString(), name = "Other" };
        AsMcpToken(owner);
        AsMcpToken(viewer, canWrite: true);

        var readOnly = await CallAsync(owner, "update_movement", arguments);
        var notAllowed = await CallAsync(viewer, "update_movement", arguments);

        readOnly.Should().Contain("read_only_connection");
        notAllowed.Should().Be("""{"error":"not_found_or_no_access"}""");
    }

    [Fact]
    public async Task OnlyAnMcpToken_GetsIn_AndWithoutOne_The401SaysWhereToSignIn()
    {
        var (_, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var anonymous = _factory.CreateAuthenticatedClient();
        anonymous.DefaultRequestHeaders.Add(TestAuthHeaders.Anonymous, "1");

        var appToken = await RpcAsync(owner, "tools/list");
        var none = await RpcAsync(anonymous, "tools/list");
        var metadata = JsonNode.Parse(await anonymous.GetStringAsync(".well-known/oauth-protected-resource/accounts/mcp", TestContext.Current.CancellationToken))!;
        var rootMetadata = JsonNode.Parse(await anonymous.GetStringAsync(".well-known/oauth-protected-resource", TestContext.Current.CancellationToken))!;

        appToken.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        none.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        none.Headers.WwwAuthenticate.ToString().Should().Contain("resource_metadata=\"http://localhost/.well-known/oauth-protected-resource/mcp\"");
        metadata["resource"]!.GetValue<string>().Should().Be("http://localhost/mcp");
        metadata["scopes_supported"]![0]!.GetValue<string>().Should().Be(McpTokens.Scope);
        metadata["scopes_supported"]!.AsArray().Select(x => x!.GetValue<string>()).Should().Contain(McpTokens.PlanningScope);
        metadata["authorization_servers"]!.AsArray().Should().HaveCount(1);
        metadata["authorization_servers"]![0]!.GetValue<string>().Should().EndWith("/");
        rootMetadata.ToJsonString().Should().Be(metadata.ToJsonString());
    }

    [Theory]
    [InlineData("https://identity.lemven.com", "https://identity.lemven.com/")]
    [InlineData("https://identity.lemven.com/", "https://identity.lemven.com/")]
    [InlineData("https://identity.lemven.com/tenant", "https://identity.lemven.com/tenant/")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void AuthorizationServerUrl_NormalizesTrailingSlashToMatchOpenIddictIssuer(string? authority, string expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["IdentityProvider:Authority"] = authority })
            .Build();

        Andor.Accounts.RestApi.Mcp.LemvenMcp.AuthorizationServerUrl(configuration).Should().Be(expected);
    }

    [Fact]
    public async Task Mcp_SetMovementRepeat_OnSplitMovement_AndUpdateLines_WithApplyToFuture()
    {
        var ct = TestContext.Current.CancellationToken;
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var home = await CreateCategoryAsync(owner, accountId, "Home");
        var electricity = await CreateSubCategoryAsync(owner, accountId, home.Id, "Electricity");
        var gas = await CreateSubCategoryAsync(owner, accountId, home.Id, "Gas");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Direct debit", Kind = 6 });

        var now = DateTime.UtcNow;
        var startDate = new DateTime(now.Year, now.Month, Math.Min(10, DateTime.DaysInMonth(now.Year, now.Month)), 12, 0, 0, DateTimeKind.Utc);
        var created = await ReadAsync<FinancialMovementOutput>(await owner.PostAsJsonAsync(
            $"v1/account/{accountId}/financial-movement",
            new Andor.Accounts.Contracts.FinancialMovements.Resquests.RegisterFinancialMovementInput
            {
                Date = startDate,
                Name = "GALP",
                Value = 191.49m,
                PaymentMethodId = Guid.Parse(debit.Id),
                StatusId = 1,
                Lines =
                [
                    new Andor.Accounts.Contracts.FinancialMovements.Resquests.MovementLineInput(Guid.Parse(electricity.Id), 163.98m),
                    new Andor.Accounts.Contracts.FinancialMovements.Resquests.MovementLineInput(Guid.Parse(gas.Id), 27.51m),
                ],
            }, ComponentTestJson.Options, ct));

        AsPlanner(owner, canWrite: true);
        var account_id = accountId.ToString();

        var repeated = await CallAsync(owner, "set_movement_repeat", new { account_id, movement_id = created.Id.ToString(), unit = "month" });
        repeated.Should().Contain("\"ok\":true");

        var nextMonth = startDate.AddMonths(1);
        var listedNext = JsonNode.Parse(await CallAsync(owner, "list_movements",
            new { account_id, year = nextMonth.Year, month = nextMonth.Month }))!;
        var nextItem = listedNext["items"]!.AsArray().Should().ContainSingle().Subject!;
        nextItem["value"]!.GetValue<decimal>().Should().Be(191.49m);
        nextItem["isRecurring"]!.GetValue<bool>().Should().BeTrue();
        nextItem["split"]!.AsArray().Should().HaveCount(2);
        nextItem["split"]![0]!["subCategoryId"]!.GetValue<string>().Should().Be(electricity.Id);

        var repeating = JsonNode.Parse(await CallAsync(owner, "list_repeating_payments",
            new { account_id, year = startDate.Year }))!;
        var subs = repeating["subcategories"]!.AsArray();
        subs.Single(s => s!["subcategoryId"]!.GetValue<string>() == electricity.Id)!["monthlyAmount"]!.GetValue<decimal>().Should().Be(163.98m);
        subs.Single(s => s!["subcategoryId"]!.GetValue<string>() == gas.Id)!["monthlyAmount"]!.GetValue<decimal>().Should().Be(27.51m);

        // Changing value alone on a split movement is still refused
        var valueOnly = await CallAsync(owner, "update_movement",
            new { account_id, movement_id = nextItem["id"]!.GetValue<string>(), value = 130m });
        valueOnly.Should().Contain("\"ok\":false");

        // Updating split lines with apply_to_future updates this and following months
        var updatedLines = await CallAsync(owner, "update_movement", new
        {
            account_id,
            movement_id = nextItem["id"]!.GetValue<string>(),
            lines = new[]
            {
                new { subcategoryId = electricity.Id, value = 100m, description = "Est. power" },
                new { subcategoryId = gas.Id, value = 30m, description = "Est. gas" },
            },
            apply_to_future = true,
        });
        updatedLines.Should().Contain("\"ok\":true");

        var monthAfter = startDate.AddMonths(2);
        var listedAfter = JsonNode.Parse(await CallAsync(owner, "list_movements",
            new { account_id, year = monthAfter.Year, month = monthAfter.Month }))!;
        var afterItem = listedAfter["items"]!.AsArray().Should().ContainSingle().Subject!;
        afterItem["value"]!.GetValue<decimal>().Should().Be(130m);
        afterItem["split"]!.AsArray().Select(l => l!["value"]!.GetValue<decimal>()).Should().Equal(100m, 30m);
    }

    [Fact]
    public async Task Mcp_UpdateMovement_DiscountAndCashback_AddEditRemove_AndApplyToFuture()
    {
        var ct = TestContext.Current.CancellationToken;
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var debts = await CreateCategoryAsync(owner, accountId, "Debts");
        var financing = await CreateSubCategoryAsync(owner, accountId, debts.Id, "Financing");
        var debit = await CreatePaymentMethodAsync(owner, accountId, new CreatePaymentMethodInput { Name = "Direct debit", Kind = 6 });

        var now = DateTime.UtcNow;
        var startDate = new DateTime(now.Year, now.Month, Math.Min(12, DateTime.DaysInMonth(now.Year, now.Month)), 12, 0, 0, DateTimeKind.Utc);
        var created = await ReadAsync<FinancialMovementOutput>(await owner.PostAsJsonAsync(
            $"v1/account/{accountId}/financial-movement",
            new Andor.Accounts.Contracts.FinancialMovements.Resquests.RegisterFinancialMovementInput
            {
                Date = startDate,
                Name = "COBR.EMPREST.",
                Value = 524m,
                SubCategoryId = Guid.Parse(financing.Id),
                PaymentMethodId = Guid.Parse(debit.Id),
                StatusId = 1,
                RepeatMonthly = true,
            }, ComponentTestJson.Options, ct));

        AsPlanner(owner, canWrite: true);
        var account_id = accountId.ToString();
        var movement_id = created.Id.ToString();

        // Contradictory discount + remove_discount refused
        var badCombo = await CallAsync(owner, "update_movement", new
        {
            account_id,
            movement_id,
            discount = new { kind = "promotion", value = 10m },
            remove_discount = true,
        });
        badCombo.Should().Contain("invalid_arguments");

        // Add promotion discount
        var addPromo = await CallAsync(owner, "update_movement", new
        {
            account_id,
            movement_id,
            discount = new { kind = "promotion", value = 20m },
        });
        addPromo.Should().Contain("\"ok\":true");

        var afterPromo = JsonNode.Parse(await CallAsync(owner, "list_movements",
            new { account_id, year = startDate.Year, month = startDate.Month }))!;
        var promoItem = afterPromo["items"]!.AsArray().Single(i => i!["id"]!.GetValue<string>() == movement_id)!;
        promoItem["discount"]!["kind"]!.GetValue<string>().Should().Be("promotion");
        promoItem["discount"]!["value"]!.GetValue<decimal>().Should().Be(20m);
        promoItem["grossValue"]!.GetValue<decimal>().Should().Be(544m);

        // Replace with cashback and apply_to_future -> generates cashback credit in this and future months
        var arrival = startDate.ToString("yyyy-MM-dd");
        var addCashback = await CallAsync(owner, "update_movement", new
        {
            account_id,
            movement_id,
            discount = new { kind = "cashback", value = 84.62m, expectedAt = arrival },
            apply_to_future = true,
        });
        addCashback.Should().Contain("\"ok\":true");

        var thisMonth = JsonNode.Parse(await CallAsync(owner, "list_movements",
            new { account_id, year = startDate.Year, month = startDate.Month }))!["items"]!.AsArray();
        var thisCredit = thisMonth.Should().ContainSingle(i => i!["cashbackOf"] != null && i["cashbackOf"]!.GetValue<string>() == movement_id).Subject!;
        thisCredit["value"]!.GetValue<decimal>().Should().Be(84.62m);

        // Repeating the cashback credit child directly via MCP is refused
        var repeatChild = await CallAsync(owner, "set_movement_repeat",
            new { account_id, movement_id = thisCredit["id"]!.GetValue<string>(), unit = "month" });
        repeatChild.Should().Contain("error");

        var nextMonth = startDate.AddMonths(1);
        var nextItems = JsonNode.Parse(await CallAsync(owner, "list_movements",
            new { account_id, year = nextMonth.Year, month = nextMonth.Month }))!["items"]!.AsArray();
        var nextParent = nextItems.Should().ContainSingle(i => i!["cashbackOf"] == null).Subject!;
        var nextParentId = nextParent["id"]!.GetValue<string>();
        var nextCredit = nextItems.Should().ContainSingle(i => i!["cashbackOf"] != null && i["cashbackOf"]!.GetValue<string>() == nextParentId).Subject!;
        nextParent["discount"]!["kind"]!.GetValue<string>().Should().Be("cashback");
        nextParent["discount"]!["value"]!.GetValue<decimal>().Should().Be(84.62m);
        nextCredit["value"]!.GetValue<decimal>().Should().Be(84.62m);

        // Update cashback amount with apply_to_future
        var editCashback = await CallAsync(owner, "update_movement", new
        {
            account_id,
            movement_id,
            discount = new { kind = "cashback", value = 50m, expectedAt = arrival },
            apply_to_future = true,
        });
        editCashback.Should().Contain("\"ok\":true");

        var nextAfterEdit = JsonNode.Parse(await CallAsync(owner, "list_movements",
            new { account_id, year = nextMonth.Year, month = nextMonth.Month }))!["items"]!.AsArray();
        nextAfterEdit.Single(i => i!["cashbackOf"]?.GetValue<string>() == nextParent["id"]!.GetValue<string>())!["value"]!
            .GetValue<decimal>().Should().Be(50m);

        // Remove discount with apply_to_future -> clears discount and removes cashback children in this and future months
        var removed = await CallAsync(owner, "update_movement", new
        {
            account_id,
            movement_id,
            remove_discount = true,
            apply_to_future = true,
        });
        removed.Should().Contain("\"ok\":true");

        var thisAfterRemove = JsonNode.Parse(await CallAsync(owner, "list_movements",
            new { account_id, year = startDate.Year, month = startDate.Month }))!["items"]!.AsArray();
        thisAfterRemove.Should().ContainSingle(i => i!["id"]!.GetValue<string>() == movement_id);
        thisAfterRemove.Single()!["discount"].Should().BeNull();

        var nextAfterRemove = JsonNode.Parse(await CallAsync(owner, "list_movements",
            new { account_id, year = nextMonth.Year, month = nextMonth.Month }))!["items"]!.AsArray();
        nextAfterRemove.Should().ContainSingle();
        nextAfterRemove.Single()!["discount"].Should().BeNull();
    }

    [Fact]
    public async Task Mcp_UpdateMovement_ValidatesLinesAndDiscountArguments_AndListsCardCredit()
    {
        var ct = TestContext.Current.CancellationToken;
        var (accountId, owner, _) = await new AccountsTestApi(_factory).CreateBudgetAsync();
        var home = await CreateCategoryAsync(owner, accountId, "Home");
        var power = await CreateSubCategoryAsync(owner, accountId, home.Id, "Power");
        var work = await CreateCategoryAsync(owner, accountId, "Work", MovementType.MoneyDeposit);
        var salary = await CreateSubCategoryAsync(owner, accountId, work.Id, "Salary");
        var card = await CreatePaymentMethodAsync(owner, accountId,
            new CreatePaymentMethodInput { Name = "Card", Kind = (int)PaymentMethodKind.Credit, ClosingDay = 25, DueDay = 5 });

        var now = DateTime.UtcNow;
        var today = new DateTime(now.Year, now.Month, Math.Min(10, DateTime.DaysInMonth(now.Year, now.Month)), 12, 0, 0, DateTimeKind.Utc);
        var purchase = await ReadAsync<FinancialMovementOutput>(await owner.PostAsJsonAsync(
            $"v1/account/{accountId}/financial-movement",
            new Andor.Accounts.Contracts.FinancialMovements.Resquests.RegisterFinancialMovementInput
            {
                Date = today,
                Name = "STORE",
                Value = 200m,
                SubCategoryId = Guid.Parse(power.Id),
                PaymentMethodId = Guid.Parse(card.Id),
                StatusId = 1,
            }, ComponentTestJson.Options, ct));
        var credit = await ReadAsync<FinancialMovementOutput>(await owner.PostAsJsonAsync(
            $"v1/account/{accountId}/financial-movement",
            new Andor.Accounts.Contracts.FinancialMovements.Resquests.RegisterFinancialMovementInput
            {
                Date = today,
                Name = "REFUND",
                Value = 25m,
                SubCategoryId = Guid.Parse(power.Id),
                PaymentMethodId = Guid.Parse(card.Id),
                StatusId = 1,
                CardCredit = new Andor.Accounts.Contracts.FinancialMovements.Resquests.MovementCardCreditInput("refund", purchase.Id),
            }, ComponentTestJson.Options, ct));

        AsPlanner(owner, canWrite: true);
        var account_id = accountId.ToString();
        var movement_id = purchase.Id.ToString();

        // Argument validation branches in update_movement
        (await CallAsync(owner, "update_movement", new { account_id, movement_id, lines = Array.Empty<object>() }))
            .Should().Contain("invalid_arguments");
        (await CallAsync(owner, "update_movement", new { account_id, movement_id, lines = new[] { new { subcategoryId = "not-a-guid", value = 10m } } }))
            .Should().Contain("invalid_arguments");
        (await CallAsync(owner, "update_movement", new { account_id, movement_id, discount = new { kind = "unknown", value = 10m } }))
            .Should().Contain("invalid_discount");
        (await CallAsync(owner, "update_movement", new { account_id, movement_id, discount = new { kind = "cashback", value = 10m, expectedAt = "bad-date" } }))
            .Should().Contain("invalid_date");
        (await CallAsync(owner, "update_movement", new { account_id, movement_id, discount = new { kind = "cashback", value = 10m, expectedAt = today.ToString("yyyy-MM-dd"), destination = "mars" } }))
            .Should().Contain("invalid_discount");

        // Mismatched subcategory type in lines is refused by PatchRefusal
        var wrongLineType = await CallAsync(owner, "update_movement", new
        {
            account_id,
            movement_id,
            lines = new[]
            {
                new { subcategoryId = power.Id, value = 100m },
                new { subcategoryId = salary.Id, value = 100m },
            },
        });
        wrongLineType.Should().Contain("\"ok\":false");

        // Valid card cashback to invoice succeeds
        var invoiceCashback = await CallAsync(owner, "update_movement", new
        {
            account_id,
            movement_id,
            discount = new { kind = "cashback", value = 20m, expectedAt = today.ToString("yyyy-MM-dd"), destination = "invoice" },
        });
        invoiceCashback.Should().Contain("\"ok\":true");

        // Card credit cannot repeat via MCP and is exposed in list_movements
        var repeatCardCredit = await CallAsync(owner, "set_movement_repeat",
            new { account_id, movement_id = credit.Id.ToString(), unit = "month" });
        repeatCardCredit.Should().Contain("error");

        var listed = JsonNode.Parse(await CallAsync(owner, "list_movements",
            new { account_id, year = today.Year, month = today.Month }))!["items"]!.AsArray();
        var listedCredit = listed.Single(i => i!["id"]!.GetValue<string>() == credit.Id.ToString())!;
        listedCredit["cardCredit"]!["kind"]!.GetValue<string>().Should().Be("refund");
        listedCredit["cardCredit"]!["offsetsExpense"]!.GetValue<bool>().Should().BeTrue();
    }
}
