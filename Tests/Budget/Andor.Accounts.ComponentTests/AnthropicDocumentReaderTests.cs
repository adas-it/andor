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

/// <summary>The reading of a document against answers of the Messages API written by hand (no network).</summary>
public sealed class AnthropicDocumentReaderTests
{
    private sealed class Api(params string[] answers) : HttpMessageHandler
    {
        public List<JsonNode> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;
            Requests.Add(body);
            var text = answers[Math.Min(Requests.Count, answers.Length) - 1];
            return text == "error"
                ? new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"type":"error","error":{"type":"invalid_request_error","message":"no"}}""", Encoding.UTF8, "application/json"),
                }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new
                    {
                        id = "msg_1", type = "message", role = "assistant", model = body["model"]!.GetValue<string>(),
                        content = new[] { new { type = "text", text } }, stop_reason = "end_turn", stop_sequence = (string?)null,
                        usage = new { input_tokens = 10, output_tokens = 5 },
                    }), Encoding.UTF8, "application/json"),
                };
        }
    }

    private static readonly DocumentFile Pdf = new([1, 2, 3], "application/pdf", "bill.pdf");

    private static AnthropicDocumentReader Reader(Api api)
        => new(Options.Create(new AiOptions { ApiKey = "test-key" }), Options.Create(new AssistantOptions()),
            NullLogger<AnthropicDocumentReader>.Instance, new HttpClient(api));

    private static string Bill(decimal gas) => JsonSerializer.Serialize(new
    {
        documentType = "invoice", issuer = new { name = "Energy Co", taxId = "" }, total = 100, currency = "EUR",
        parts = new[] { new { label = "Power", service = "electricity", net = 60, taxes = 15, amount = 75m }, new { label = "Gas", service = "natural_gas", net = 20, taxes = 5, amount = gas } },
    });

    [Fact]
    public async Task ADocumentThatAddsUp_IsReadOnceByTheSmallModel()
    {
        var api = new Api(Bill(25));

        var result = await Reader(api).ReadAsync(Pdf, CancellationToken.None);

        result.Status.Should().Be(ExtractionStatus.Ok);
        result.Content!.Parts.Should().HaveCount(2);
        result.Calls.Should().ContainSingle().Which.Model.Should().Be("claude-haiku-5-5");
        var request = api.Requests.Should().ContainSingle().Subject;
        request["messages"]![0]!["content"]![0]!["type"]!.GetValue<string>().Should().Be("document");
        request["output_config"]!["format"]!["type"]!.GetValue<string>().Should().Be("json_schema");
    }

    [Fact]
    public async Task OneThatDoesNotAddUp_IsReadAgainByTheMainModel_AndBothCount()
    {
        var api = new Api(Bill(5), Bill(25));

        var result = await Reader(api).ReadAsync(Pdf, CancellationToken.None);

        result.Content!.Parts[1].Amount.Should().Be(25);
        result.Calls.Select(c => c.Model).Should().Equal("claude-haiku-5-5", "claude-sonnet-5-6");
    }

    [Fact]
    public async Task ASecondTryThatFails_KeepsTheFirstReading()
    {
        var result = await Reader(new Api(Bill(5), "error")).ReadAsync(Pdf, CancellationToken.None);

        result.Status.Should().Be(ExtractionStatus.Ok);
        result.Content!.Parts[1].Amount.Should().Be(5);
    }

    [Theory]
    [InlineData("error")]
    [InlineData("not json")]
    public async Task ABadAnswer_IsUnavailable(string answer)
    {
        var result = await Reader(new Api(answer)).ReadAsync(Pdf, CancellationToken.None);

        result.Content.Should().BeNull();
        result.Status.Should().Be(ExtractionStatus.Unavailable);
    }

    [Fact]
    public async Task ADetail_GivesOnlyFacts()
    {
        var api = new Api("""{"facts":[{"label":"Meter","value":"ZX-1"}]}""");

        var result = await Reader(api).ReadDetailAsync(Pdf, "which meter?", CancellationToken.None);

        result.Facts.Should().ContainSingle().Which.Value.Should().Be("ZX-1");
        api.Requests[0]["messages"]![0]!.ToJsonString().Should().Contain("which meter?");
    }
}
