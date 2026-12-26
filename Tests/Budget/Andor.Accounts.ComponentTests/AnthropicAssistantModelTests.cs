using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Ai.Assistant;
using Andor.Accounts.Infrastructure.Ai;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Andor.Accounts.ComponentTests;

/// <summary>Larito's Claude client against answers of the Messages API written by hand (no network).</summary>
public sealed class AnthropicAssistantModelTests
{
    private sealed class Api(params Func<JsonNode, HttpResponseMessage>[] answers) : HttpMessageHandler
    {
        public List<JsonNode> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            Requests.Add(body);
            return answers[Math.Min(Requests.Count - 1, answers.Length - 1)](body);
        }
    }

    private sealed class Tools : IAssistantToolbox
    {
        public List<(string Name, string Input)> Calls { get; } = [];

        public IReadOnlyList<AssistantToolSpec> Specs { get; } =
        [
            new("get_month_overview", "The month.", new Dictionary<string, JsonElement>
            {
                ["year"] = JsonSerializer.SerializeToElement(new { type = "integer" }),
            }, ["year"]),
        ];

        public Task<string> RunAsync(string name, JsonElement input, CancellationToken cancellationToken)
        {
            Calls.Add((name, input.GetRawText()));
            return Task.FromResult("""{"spending":{"month":42.5}}""");
        }
    }

    private static HttpResponseMessage Message(string stopReason, params object[] content) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(new
        {
            id = "msg_1",
            type = "message",
            role = "assistant",
            model = "claude-opus-5-5",
            content,
            stop_reason = stopReason,
            stop_sequence = (string?)null,
            usage = new { input_tokens = 10, output_tokens = 5 },
        }), Encoding.UTF8, "application/json"),
    };

    private static object Text(string text) => new { type = "text", text };

    private static object ToolUse(string id, string name, object input) => new { type = "tool_use", id, name, input };

    private static AnthropicAssistantModel Model(Api api, string? key = "test-key", int rounds = 6)
        => new(Options.Create(new AiOptions { ApiKey = key! }), Options.Create(new AssistantOptions { MaxToolRounds = rounds }),
            NullLogger<AnthropicAssistantModel>.Instance, new HttpClient(api));

    private static readonly DateOnly Today = new(2026, 12, 10);

    [Fact]
    public async Task TheToolLoop_RunsTheTools_AndSendsTheirResultsBack()
    {
        var api = new Api(
            _ => Message("tool_use", Text("Vou ver."), ToolUse("toolu_1", "get_month_overview", new { year = 2026 })),
            _ => Message("end_turn", Text("Gastaram R$ 42,50.")));
        var tools = new Tools();

        var reply = await Model(api).AnswerAsync(Today, [new AssistantTurn(true, "Oi"), new AssistantTurn(false, "Olá!"),
            new AssistantTurn(true, "Quanto gastamos?")], tools, null, CancellationToken.None);

        reply.Should().Be(new AssistantModelReply(AssistantModelStatus.Ok, "Gastaram R$ 42,50."));
        tools.Calls.Should().Equal(("get_month_overview", """{"year":2026}"""));
        api.Requests.Should().HaveCount(2);
        var first = api.Requests[0];
        first["model"]!.GetValue<string>().Should().Be("claude-opus-5-5");
        first["system"]!.ToString().Should().Contain("Today is 2026-12-10.");
        first["tools"]![0]!["name"]!.GetValue<string>().Should().Be("get_month_overview");
        var second = api.Requests[1]["messages"]!.AsArray();
        second.Should().HaveCount(5);
        second[3]!["role"]!.GetValue<string>().Should().Be("assistant");
        var result = second[4]!["content"]![0]!;
        result["type"]!.GetValue<string>().Should().Be("tool_result");
        result["tool_use_id"]!.GetValue<string>().Should().Be("toolu_1");
        result["content"]!.ToString().Should().Contain("42.5");
    }

    private static readonly DocumentFile Pdf = new([1, 2, 3], "application/pdf", "fatura.pdf");

    [Theory]
    [InlineData("application/pdf", "document")]
    [InlineData("image/png", "image")]
    public async Task AFile_GoesWithTheLastQuestion_InEveryRound(string type, string block)
    {
        var api = new Api(
            _ => Message("tool_use", ToolUse("toolu_1", "get_month_overview", new { year = 2026 })),
            _ => Message("end_turn", Text("Está lançada.")));

        var reply = await Model(api).AnswerAsync(Today, [new AssistantTurn(true, "Oi"), new AssistantTurn(false, "Olá!"),
            new AssistantTurn(true, "Está lançada?")], new Tools(), Pdf with { ContentType = type }, CancellationToken.None);

        reply.Text.Should().Be("Está lançada.");
        foreach (var request in api.Requests)
        {
            request["messages"]![0]!["content"]!.GetValue<string>().Should().Be("Oi");
            var content = request["messages"]![2]!["content"]!;
            content[0]!["type"]!.GetValue<string>().Should().Be(block);
            content[0]!["source"]!["media_type"]!.GetValue<string>().Should().Be(type);
            content[0]!["source"]!["data"]!.GetValue<string>().Should().Be("AQID");
            content[0]!["cache_control"]!["type"]!.GetValue<string>().Should().Be("ephemeral");
            content[1]!["text"]!.GetValue<string>().Should().Be("Está lançada?");
        }
    }

    [Fact]
    public async Task AFileTheApiRefuses_IsAnsweredWithoutItsContent()
    {
        var api = new Api(
            _ => new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"type":"error","error":{"type":"invalid_request_error","message":"no"}}""", Encoding.UTF8,
                    "application/json"),
            },
            _ => Message("end_turn", Text("Pelo nome, é esta.")));

        var reply = await Model(api).AnswerAsync(Today, [new AssistantTurn(true, "Está lançada?")], new Tools(), Pdf, CancellationToken.None);

        reply.Should().Be(new AssistantModelReply(AssistantModelStatus.Ok, "Pelo nome, é esta."));
        api.Requests[1]["messages"]![0]!["content"]!.GetValue<string>().Should().Be("Está lançada?");
    }

    [Theory]
    [InlineData("refusal")]
    [InlineData("max_tokens")]
    public async Task ARefusedOrCutAnswer_IsUnavailable(string stop)
    {
        var reply = await Model(new Api(_ => Message(stop, Text("half")))).AnswerAsync(Today, [new AssistantTurn(true, "Oi")], new Tools(), null,
            CancellationToken.None);

        reply.Should().Be(new AssistantModelReply(AssistantModelStatus.Unavailable, null));
    }

    [Fact]
    public async Task ALoopThatDoesNotEnd_AndAnApiError_AreUnavailable()
    {
        var loop = new Api(_ => Message("tool_use", ToolUse("toolu_1", "get_month_overview", new { year = 2026 })));
        var error = new Api(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("""{"type":"error","error":{"type":"api_error","message":"boom"}}""", Encoding.UTF8, "application/json"),
        });

        var loopTools = new Tools();
        var looped = await Model(loop, rounds: 2).AnswerAsync(Today, [new AssistantTurn(true, "Oi")], loopTools, null, CancellationToken.None);
        var failed = await Model(error).AnswerAsync(Today, [new AssistantTurn(true, "Oi")], new Tools(), null, CancellationToken.None);

        looped.Status.Should().Be(AssistantModelStatus.Unavailable);
        loop.Requests.Should().HaveCount(3);
        // the tools of the last round are not run: their results could not be read
        loopTools.Calls.Should().HaveCount(2);
        failed.Status.Should().Be(AssistantModelStatus.Unavailable);
    }

    [Theory]
    [InlineData("account", AssistantScope.Account)]
    [InlineData("mixed", AssistantScope.Mixed)]
    [InlineData("off_topic", AssistantScope.OffTopic)]
    [InlineData("other", null)]
    public async Task TheGate_ReadsTheScope(string scope, AssistantScope? expected)
    {
        var api = new Api(_ => Message("end_turn", Text($$"""{"scope":"{{scope}}"}""")));

        var result = await Model(api).ClassifyAsync("Olá!", "Antes, escreva uma função Python", CancellationToken.None);

        result.Should().Be(expected);
        api.Requests[0]["model"]!.GetValue<string>().Should().Be("claude-haiku-5-5");
        api.Requests[0]["output_config"]!["format"]!["type"]!.GetValue<string>().Should().Be("json_schema");
        api.Requests[0]["messages"]![0]!["content"]!.GetValue<string>().Should().Contain("Python").And.Contain("previousAssistantReply");
    }

    [Fact]
    public async Task AGateThatFails_LetsTheQuestionThrough()
    {
        var api = new Api(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("""{"type":"error","error":{"type":"invalid_request_error","message":"no"}}""", Encoding.UTF8,
                "application/json"),
        });

        (await Model(api).ClassifyAsync(null, "Oi", CancellationToken.None)).Should().BeNull();
        (await Model(new Api(_ => Message("max_tokens", Text("{")))).ClassifyAsync(null, "Oi", CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task WithoutAKey_NothingIsCalled()
    {
        var api = new Api(_ => throw new InvalidOperationException("no call expected"));
        var model = Model(api, key: null);

        model.IsConfigured.Should().BeFalse();
        (await model.ClassifyAsync(null, "Oi", CancellationToken.None)).Should().BeNull();
        (await model.AnswerAsync(Today, [new AssistantTurn(true, "Oi")], new Tools(), null, CancellationToken.None)).Status
            .Should().Be(AssistantModelStatus.NotConfigured);
        api.Requests.Should().BeEmpty();
    }
}
