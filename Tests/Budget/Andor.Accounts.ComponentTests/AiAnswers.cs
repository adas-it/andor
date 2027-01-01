using System.Net;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Andor.Accounts.Application.Ai;
using Andor.Accounts.Application.Ai.Assistant;
using Andor.Accounts.Infrastructure.Ai;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit.Sdk;

namespace Andor.Accounts.ComponentTests;

/// <summary>
/// The answers of the AI to the documents of the tests, recorded in <c>Fixtures/AiAnswers/</c>. By default a test gets the
/// recorded answer, through all the code that would call the API: no key, no network, no cost. The real AI is called only with
/// <c>LEMVEN_AI_REAL=1</c>, and the answer is recorded again when the test passes. A recording made with other instructions,
/// answer format, model, account data or file fails the test, saying what changed: that is when to record again.
/// </summary>
/// <remarks>This repository is public: only for documents without personal data, never for <c>Fixtures/Private/</c>.</remarks>
internal sealed class AiAnswers : HttpMessageHandler
{
    public const string Switch = "LEMVEN_AI_REAL";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly string _path;
    private readonly string? _key;
    private readonly HttpMessageInvoker? _api;
    private readonly JsonArray _recorded;
    private readonly JsonArray _made = [];
    private string? _problem;

    /// <param name="key">Null to answer with the recording.</param>
    private AiAnswers(string path, string? key, HttpMessageHandler? api)
    {
        (_path, _key) = (path, key);
        _api = key is null ? null : new HttpMessageInvoker(api ?? new SocketsHttpHandler());
        _recorded = key is null && File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path))!["calls"]!.AsArray() : [];
    }

    public static bool Real => Environment.GetEnvironmentVariable(Switch) is "1" or "true";

    /// <summary>The settings the service is published with, so that changing the model there also asks for new recordings.</summary>
    private static readonly IConfiguration Settings = new ConfigurationBuilder().AddJsonFile(PathOf("../../../Src/Budget/Andor.Accounts.Service/appsettings.json")).Build();

    /// <summary>The key when the real AI was asked for; skips the test when it was and there is none.</summary>
    public static string? RealKey()
    {
        if (!Real)
        {
            return null;
        }

        var key = AnthropicExtractorExternalTests.ApiKey();
        Assert.SkipWhen(key is null, AnthropicExtractorExternalTests.NoKey);
        return key;
    }

    /// <summary>Runs a test that calls the AI. <paramref name="name"/> is the recording of that test alone.</summary>
    public static Task RunAsync(string name, Func<AiAnswers, Task> test) => RunAsync(PathOf($"Fixtures/AiAnswers/{name}.json"), RealKey(), null, test);

    internal static async Task RunAsync(string path, string? key, HttpMessageHandler? api, Func<AiAnswers, Task> test)
    {
        using var answers = new AiAnswers(path, key, api);
        try
        {
            await test(answers);
        }
        catch (Exception) when (answers._problem is not null)
        {
            // the code under test turns a refused call into "unavailable": say why instead
        }

        if (answers._problem is { } problem)
        {
            throw new XunitException(problem);
        }

        answers.Keep();
    }

    public AnthropicDocumentExtractor Extractor(ILogger<AnthropicDocumentExtractor> logger) => new(AiOptions(), logger, new HttpClient(this, false) { Timeout = Timeout.InfiniteTimeSpan });

    public AnthropicDocumentReader Reader()
        => new(AiOptions(), Options.Create(Settings.GetSection(AssistantOptions.SectionName).Get<AssistantOptions>()!), NullLogger<AnthropicDocumentReader>.Instance,
            new HttpClient(this, false) { Timeout = Timeout.InfiniteTimeSpan });

    private IOptions<AiOptions> AiOptions()
    {
        var options = Settings.GetSection(Andor.Accounts.Application.Ai.AiOptions.SectionName).Get<AiOptions>()!;
        options.ApiKey = _key ?? "recorded";
        return Options.Create(options);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var asked = Fingerprint(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject());
        if (_api is null)
        {
            return Answer(asked);
        }

        var response = await _api.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            _made.Add(new JsonObject { ["request"] = asked, ["answer"] = WithoutThinking(JsonNode.Parse(body)!) });
        }

        var copy = Response(response.StatusCode, body);
        response.Dispose();
        return copy;
    }

    private HttpResponseMessage Answer(JsonObject asked)
    {
        var name = Path.GetFileNameWithoutExtension(_path);
        var call = _made.Count;
        _made.Add(asked.DeepClone());
        if (call >= _recorded.Count)
        {
            return Refuse(call == 0 ? $"There is no recorded answer of the AI for \"{name}\"." : $"The recording \"{name}\" has {call} call(s) and the code made one more.");
        }

        var recorded = _recorded[call]!["request"]!.AsObject();
        var changed = asked.Select(p => p.Key).Union(recorded.Select(p => p.Key)).Where(k => !JsonNode.DeepEquals(asked[k], recorded[k])).ToList();
        return changed.Count == 0
            ? Response(HttpStatusCode.OK, _recorded[call]!["answer"]!.ToJsonString())
            : Refuse($"The recorded answer of the AI for \"{name}\" is out of date. Changed since: {string.Join(", ", changed)}.");
    }

    private HttpResponseMessage Refuse(string problem)
    {
        _problem ??= $"{problem} Record it with the real AI (it needs the key and costs a little): {Switch}=1 dotnet test --filter Category=External. " +
                     "See Fixtures/AiAnswers/README.md.";
        return Response(HttpStatusCode.BadRequest, """{"type":"error","error":{"type":"invalid_request_error","message":"no recording"}}""");
    }

    private static HttpResponseMessage Response(HttpStatusCode status, string body) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>Only an answer that passed the test is kept.</summary>
    private void Keep()
    {
        if (_api is null || _made.Count == 0)
        {
            return;
        }

        _ = Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, new JsonObject { ["recordedOn"] = DateTime.UtcNow.ToString("yyyy-MM-dd"), ["calls"] = _made.DeepClone() }.ToJsonString(Indented) + "\n");
    }

    /// <summary>
    /// What may change the answer, each part apart to say which one did. The limit of tokens is left out: it does not change an
    /// answer that fits. Line ends are the same on every system.
    /// </summary>
    private static JsonObject Fingerprint(JsonObject body)
    {
        var rest = body.DeepClone().AsObject();
        _ = rest.Remove("max_tokens");
        var settings = rest["output_config"]?.AsObject();
        var content = rest["messages"]!.AsArray().SelectMany(m => m!["content"]!.AsArray()).Select(c => c!.AsObject()).ToList();
        var files = content.Where(c => c.ContainsKey("source")).Select(c => c.ToJsonString());
        var texts = content.Where(c => !c.ContainsKey("source")).Select(c => c.ToJsonString());
        var parts = new JsonObject
        {
            ["model"] = rest["model"]!.GetValue<string>(),
            ["effort"] = settings?["effort"]?.GetValue<string>(),
            ["instructions"] = Hash(rest["system"]?.ToJsonString()),
            ["answerFormat"] = Hash(settings?["format"]?.ToJsonString()),
            ["accountAndQuestion"] = Hash(string.Concat(texts)),
            ["file"] = Hash(string.Concat(files)),
        };
        foreach (var known in new[] { "model", "system", "messages" })
        {
            _ = rest.Remove(known);
        }

        _ = settings?.Remove("effort");
        _ = settings?.Remove("format");
        parts["otherSettings"] = Hash(rest.ToJsonString());
        return parts;
    }

    private static string Hash(string? json)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes((json ?? string.Empty).Replace("\\r\\n", "\\n", StringComparison.Ordinal))))[..16];

    private static JsonNode WithoutThinking(JsonNode answer)
    {
        var content = answer["content"]!.AsArray();
        foreach (var block in content.Where(b => b!["type"]!.GetValue<string>() != "text").ToList())
        {
            _ = content.Remove(block);
        }

        return answer;
    }

    private static string PathOf(string relative, [CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, relative));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _api?.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>The same id for the same name in every run: the AI answers with the ids it was given, so a recording needs them fixed.</summary>
internal static class StableId
{
    public static Guid Of(string name) => new(SHA256.HashData(Encoding.UTF8.GetBytes(name)).AsSpan(0, 16));
}
