using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Andor.Chat.Application;
using Andor.Chat.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Andor.Chat.ComponentTests.Gateway;

/// <summary>A scripted Accounts: answers every request with the given function and records what it was asked.</summary>
internal sealed class FakeAccountsHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    public List<RecordedRequest> Requests { get; } = [];

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new RecordedRequest(request.Method, request.RequestUri!.PathAndQuery, request.Headers.Authorization, body));
        return answer(request);
    }
}

internal sealed record RecordedRequest(HttpMethod Method, string PathAndQuery, AuthenticationHeaderValue? Authorization, string? Body);

/// <summary>The Accounts gateway against a fake HTTP handler (no network): what it sends and how it reads the answers.</summary>
public sealed class AccountsGatewayTests
{
    private static readonly Guid Account = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid Ana = Guid.Parse("10000000-0000-0000-0000-000000000002");

    private readonly ChatCallerContext _caller = new();
    private readonly DefaultHttpContext _httpContext = new();

    private AccountsGateway Gateway(FakeAccountsHandler handler)
        => new(new HttpClient(handler) { BaseAddress = new Uri("http://accounts.test/") },
            new HttpContextAccessor { HttpContext = _httpContext }, _caller, NullLogger<AccountsGateway>.Instance);

    private static FakeAccountsHandler Answering(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(_ => FakeAccountsHandler.Json(body, status));

    [Fact]
    public async Task Access_reads_the_chat_access_envelope_of_the_account()
    {
        var handler = Answering("""{"data":{"isMember":true,"canView":true,"canWrite":false,"members":[]}}""");

        var access = await Gateway(handler).AccessAsync(Account, TestContext.Current.CancellationToken);

        access.Should().Be(new ChatAccess(true, true, false));
        var request = handler.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be(HttpMethod.Get);
        request.PathAndQuery.Should().Be($"/v1/account/{Account}/chat-access");
    }

    [Fact]
    public async Task Access_asks_Accounts_once_per_account_and_serves_members_from_the_same_answer()
    {
        var handler = Answering($$$"""{"data":{"isMember":true,"canView":true,"canWrite":true,"members":[{"userId":"{{{Ana}}}","name":"Ana Souza","initials":"AS"}]}}""");
        var gateway = Gateway(handler);

        await gateway.AccessAsync(Account, TestContext.Current.CancellationToken);
        var members = await gateway.MembersAsync(Account, TestContext.Current.CancellationToken);
        await gateway.AccessAsync(Account, TestContext.Current.CancellationToken);

        handler.Requests.Should().ContainSingle();
        members.Should().Equal(new ChatMember(Ana, "Ana Souza", "AS"));
    }

    [Fact]
    public async Task Access_is_asked_again_for_another_account()
    {
        var handler = Answering("""{"data":{"isMember":true,"canView":true,"canWrite":true,"members":[]}}""");
        var gateway = Gateway(handler);

        await gateway.AccessAsync(Account, TestContext.Current.CancellationToken);
        await gateway.AccessAsync(Guid.NewGuid(), TestContext.Current.CancellationToken);

        handler.Requests.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "{}")]
    [InlineData(HttpStatusCode.InternalServerError, "boom")]
    [InlineData(HttpStatusCode.OK, "null")]
    [InlineData(HttpStatusCode.OK, """{"data":null}""")]
    public async Task Access_is_denied_when_Accounts_does_not_answer_with_data(HttpStatusCode status, string body)
    {
        var access = await Gateway(Answering(body, status)).AccessAsync(Account, TestContext.Current.CancellationToken);

        access.Should().Be(new ChatAccess(false, false, false));
    }

    [Fact]
    public async Task Access_is_denied_when_Accounts_cannot_be_reached()
    {
        var handler = new FakeAccountsHandler(_ => throw new HttpRequestException("down"));

        var access = await Gateway(handler).AccessAsync(Account, TestContext.Current.CancellationToken);

        access.Should().Be(new ChatAccess(false, false, false));
        handler.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task Members_skip_ids_that_are_not_guids_and_default_missing_names()
    {
        var handler = Answering($$$"""{"data":{"isMember":true,"canView":true,"canWrite":true,"members":[{"userId":"not-a-guid","name":"X","initials":"X"},{"userId":"{{{Ana}}}"}]}}""");

        var members = await Gateway(handler).MembersAsync(Account, TestContext.Current.CancellationToken);

        members.Should().Equal(new ChatMember(Ana, string.Empty, string.Empty));
    }

    [Fact]
    public async Task Caller_token_of_the_hub_wins_over_the_request_headers()
    {
        _caller.BearerToken = "hub-token";
        _httpContext.Request.Headers.Authorization = "Bearer request-token";
        var handler = Answering("""{"data":{"isMember":true,"canView":true,"canWrite":true,"members":[]}}""");

        await Gateway(handler).AccessAsync(Account, TestContext.Current.CancellationToken);

        handler.Requests.Single().Authorization.Should().Be(new AuthenticationHeaderValue("Bearer", "hub-token"));
    }

    [Fact]
    public async Task Authorization_header_of_the_request_is_forwarded()
    {
        _httpContext.Request.Headers.Authorization = "Bearer request-token";
        var handler = Answering("""{"data":null}""");

        await Gateway(handler).AccessAsync(Account, TestContext.Current.CancellationToken);

        handler.Requests.Single().Authorization.Should().Be(new AuthenticationHeaderValue("Bearer", "request-token"));
    }

    [Fact]
    public async Task Access_token_of_the_query_string_is_forwarded_as_bearer_when_there_is_no_header()
    {
        _httpContext.Request.QueryString = new QueryString("?access_token=query-token");
        var handler = Answering("""{"data":null}""");

        await Gateway(handler).AccessAsync(Account, TestContext.Current.CancellationToken);

        handler.Requests.Single().Authorization.Should().Be(new AuthenticationHeaderValue("Bearer", "query-token"));
    }

    [Fact]
    public async Task No_token_anywhere_sends_the_request_without_authorization()
    {
        var handler = Answering("""{"data":null}""");

        await Gateway(handler).AccessAsync(Account, TestContext.Current.CancellationToken);

        handler.Requests.Single().Authorization.Should().BeNull();
    }

    [Fact]
    public async Task Movements_without_ids_do_not_call_Accounts()
    {
        var handler = Answering("""{"data":[]}""");

        var movements = await Gateway(handler).MovementsAsync(Account, [], TestContext.Current.CancellationToken);

        movements.Should().BeEmpty();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Movements_post_the_ids_and_map_the_summaries()
    {
        var id = Guid.NewGuid();
        var handler = Answering($$"""
            {"data":[{"id":"{{id}}","name":"Jantar","value":120.5,"kind":"income","date":"2026-11-20T00:00:00",
              "category":{"name":"Alimentacao","icon":"restaurant","color":"#E65100"},
              "subCategory":{"name":"Restaurantes"},"paymentMethod":{"name":"Nubank"},
              "createdBy":{"userId":"{{Ana}}"},"deletedAt":"2026-11-21T10:00:00"}]}
            """);

        var movements = await Gateway(handler).MovementsAsync(Account, [id], TestContext.Current.CancellationToken);

        movements[id].Should().Be(new Andor.Chat.Contracts.ChatMovementOutput(id.ToString(), "Jantar", 120.5m, "income", "2026-11-20",
            "Alimentacao", "restaurant", "#E65100", "Restaurantes", "Nubank", true, Ana.ToString()));
        var request = handler.Requests.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.PathAndQuery.Should().Be($"/v1/account/{Account}/financial-movement/summaries");
        request.Body.Should().Contain(id.ToString());
    }

    [Fact]
    public async Task Movement_without_optional_data_defaults_to_an_undeleted_expense()
    {
        var id = Guid.NewGuid();
        var handler = Answering($$$"""{"data":[{"id":"{{{id}}}","value":10,"date":"2026-01-02T00:00:00"}]}""");

        var movements = await Gateway(handler).MovementsAsync(Account, [id], TestContext.Current.CancellationToken);

        movements[id].Should().Be(new Andor.Chat.Contracts.ChatMovementOutput(id.ToString(), string.Empty, 10m, "expense", "2026-01-02",
            null, null, null, null, null, false, null));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "{}")]
    [InlineData(HttpStatusCode.OK, """{"data":null}""")]
    public async Task Movements_are_empty_when_Accounts_has_no_data(HttpStatusCode status, string body)
    {
        var movements = await Gateway(Answering(body, status)).MovementsAsync(Account, [Guid.NewGuid()], TestContext.Current.CancellationToken);

        movements.Should().BeEmpty();
    }

    [Fact]
    public async Task Picker_passes_the_escaped_query_and_the_window_and_returns_the_data_as_is()
    {
        var handler = Answering("""{"data":[{"id":"1"}]}""");

        var picker = await Gateway(handler).PickerAsync(Account, "a b&c", 60, TestContext.Current.CancellationToken);

        picker!.Value.GetArrayLength().Should().Be(1);
        handler.Requests.Single().PathAndQuery.Should().Be($"/v1/account/{Account}/financial-movement/picker?days=60&q=a%20b%26c");
    }

    [Fact]
    public async Task Picker_without_a_query_sends_an_empty_filter()
    {
        var handler = Answering("""{"data":[]}""");

        await Gateway(handler).PickerAsync(Account, null, 30, TestContext.Current.CancellationToken);

        handler.Requests.Single().PathAndQuery.Should().EndWith("picker?days=30&q=");
    }

    [Fact]
    public async Task Picker_is_null_when_Accounts_refuses()
    {
        var picker = await Gateway(Answering("{}", HttpStatusCode.Forbidden)).PickerAsync(Account, null, 60, TestContext.Current.CancellationToken);

        picker.Should().BeNull();
    }
}
