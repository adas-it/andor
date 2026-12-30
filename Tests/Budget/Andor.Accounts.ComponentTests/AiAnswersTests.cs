using System.Net;
using System.Text;
using Andor.Accounts.Application.Ai;
using FluentAssertions;
using Xunit.Sdk;

namespace Andor.Accounts.ComponentTests;

/// <summary>The recorder of the AI answers itself, with a made-up API: what is replayed, what is refused and what is kept.</summary>
public sealed class AiAnswersTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
    private readonly FakeApi _api = new();

    public void Dispose()
    {
        File.Delete(_path);
        _api.Dispose();
    }

    private sealed class FakeApi : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            const string body = """
                {"id":"msg_1","type":"message","role":"assistant","model":"claude-haiku-5-5","stop_reason":"end_turn","stop_sequence":null,
                 "content":[{"type":"thinking","thinking":"private thoughts","signature":"x"},{"type":"text","text":"{\"documentType\":\"receipt\",\"name\":\"Padaria\"}"}],
                 "usage":{"input_tokens":10,"output_tokens":5}}
                """;
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static async Task<ExtractionResult> ReadAsync(AiAnswers ai, string currency = "EUR", byte content = 1)
        => await ai.Extractor(new AnthropicExtractorExternalTests.ListLogger()).ExtractAsync(new DocumentFile([content], "application/pdf", "a.pdf"),
            new ExtractionContext(currency, new DateOnly(2026, 12, 30), [], [], []), TestContext.Current.CancellationToken);

    private Task RecordAsync(Func<AiAnswers, Task>? test = null) => AiAnswers.RunAsync(_path, "key", _api, test ?? (ai => ReadAsync(ai)));

    private Task ReplayAsync(Func<AiAnswers, Task> test) => AiAnswers.RunAsync(_path, null, null, test);

    [Fact]
    public async Task TheRecordedAnswer_GoesThroughTheCode_WithoutTheApi()
    {
        await RecordAsync();

        ExtractionResult? result = null;
        await ReplayAsync(async ai => result = await ReadAsync(ai));

        result!.Status.Should().Be(ExtractionStatus.Ok);
        result.Proposal!.Name.Should().Be("Padaria");
        _api.Calls.Should().Be(1, "only the recording called it");
        (await File.ReadAllTextAsync(_path, TestContext.Current.CancellationToken)).Should().NotContain("private thoughts").And.NotContain("\"key\"");
    }

    [Theory]
    [InlineData("BRL", 1, "accountAndQuestion")]
    [InlineData("EUR", 2, "file")]
    public async Task AnotherRequest_FailsSayingWhatChanged(string currency, byte content, string changed)
    {
        await RecordAsync();

        var replay = () => ReplayAsync(ai => ReadAsync(ai, currency, content));

        (await replay.Should().ThrowAsync<XunitException>()).WithMessage($"*out of date. Changed since: {changed}.*{AiAnswers.Switch}=1*");
    }

    [Theory]
    [InlineData("model")]
    [InlineData("instructions")]
    [InlineData("answerFormat")]
    public async Task ARecordingOfAnOlderVersion_FailsSayingWhatChanged(string part)
    {
        await RecordAsync();
        var recording = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(_path, TestContext.Current.CancellationToken))!;
        recording["calls"]![0]!["request"]![part] = "older";
        await File.WriteAllTextAsync(_path, recording.ToJsonString(), TestContext.Current.CancellationToken);

        // the reason comes first, even when the test itself fails because there was no answer
        var replay = () => ReplayAsync(async ai => (await ReadAsync(ai)).Status.Should().Be(ExtractionStatus.Ok));

        (await replay.Should().ThrowAsync<XunitException>()).WithMessage($"*Changed since: {part}.*");
    }

    [Fact]
    public async Task WithoutARecording_FailsSayingHowToMakeOne()
    {
        var replay = () => ReplayAsync(ai => ReadAsync(ai));

        (await replay.Should().ThrowAsync<XunitException>()).WithMessage($"*no recorded answer*{AiAnswers.Switch}=1*");
    }

    [Fact]
    public async Task ACallThatWasNotRecorded_Fails()
    {
        await RecordAsync();

        var replay = () => ReplayAsync(async ai =>
        {
            await ReadAsync(ai);
            await ReadAsync(ai);
        });

        (await replay.Should().ThrowAsync<XunitException>()).WithMessage("*one more*");
    }

    [Fact]
    public async Task AnAnswerThatFailsTheTest_IsNotKept()
    {
        var record = () => RecordAsync(async ai => (await ReadAsync(ai)).Proposal!.Name.Should().Be("Talho"));

        await record.Should().ThrowAsync<XunitException>();
        File.Exists(_path).Should().BeFalse();
    }

    [Fact]
    public async Task AnErrorOfTheApi_IsNotKept()
    {
        using var broken = new FakeApi { Status = HttpStatusCode.InternalServerError };

        await AiAnswers.RunAsync(_path, "key", broken, ai => ReadAsync(ai));

        File.Exists(_path).Should().BeFalse();
    }
}
