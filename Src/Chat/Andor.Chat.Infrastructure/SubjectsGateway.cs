using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Chat.Application;
using Andor.Chat.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Andor.Chat.Infrastructure;

/// <summary>
/// Reads Asset and Project (Goal) names and covers from the Assets and Goals services, forwarding the caller's token.
/// </summary>
public sealed class SubjectsGateway(
    IHttpClientFactory httpClientFactory,
    IHttpContextAccessor accessor,
    ChatCallerContext caller,
    ILogger<SubjectsGateway> logger) : ISubjectsGateway
{
    public const string AssetsClientName = "assets";
    public const string GoalsClientName = "goals";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyDictionary<Guid, ChatSubjectOutput>> AssetsAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ChatSubjectOutput>();
        }

        var wanted = ids.ToHashSet();
        var client = httpClientFactory.CreateClient(AssetsClientName);
        using var request = Request(HttpMethod.Get, $"v1/account/{accountId}/assets");
        var items = await SendListAsync<AssetSummaryPayload>(client, request, cancellationToken);
        var result = new Dictionary<Guid, ChatSubjectOutput>();
        foreach (var item in items)
        {
            if (wanted.Contains(item.Id))
            {
                result[item.Id] = new ChatSubjectOutput(
                    "asset",
                    item.Id.ToString(),
                    item.Name ?? string.Empty,
                    item.Color,
                    item.CoverScene,
                    item.TemplateKey,
                    false);
            }
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<Guid, ChatSubjectOutput>> ProjectsAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ChatSubjectOutput>();
        }

        var wanted = ids.ToHashSet();
        var client = httpClientFactory.CreateClient(GoalsClientName);
        using var request = Request(HttpMethod.Get, $"v1/account/{accountId}/goals");
        var items = await SendListAsync<GoalSummaryPayload>(client, request, cancellationToken);
        var result = new Dictionary<Guid, ChatSubjectOutput>();
        foreach (var item in items)
        {
            if (wanted.Contains(item.Id))
            {
                result[item.Id] = new ChatSubjectOutput(
                    "project",
                    item.Id.ToString(),
                    item.Name ?? string.Empty,
                    item.Color,
                    item.CoverScene,
                    item.TemplateKey,
                    false);
            }
        }

        return result;
    }

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        if (!string.IsNullOrWhiteSpace(caller.BearerToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", caller.BearerToken);
            return request;
        }

        var context = accessor.HttpContext;
        var header = context?.Request.Headers.Authorization.ToString();
        if (!string.IsNullOrWhiteSpace(header) && AuthenticationHeaderValue.TryParse(header, out var parsed))
        {
            request.Headers.Authorization = parsed;
        }
        else if (context?.Request.Query["access_token"].ToString() is { Length: > 0 } token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private async Task<List<T>> SendListAsync<T>(HttpClient client, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Subject service answered {Status} to {Method} {Path}.", (int)response.StatusCode, request.Method,
                    request.RequestUri?.AbsolutePath);
                return [];
            }

            var envelope = await response.Content.ReadFromJsonAsync<Envelope<List<T>>>(Json, cancellationToken);
            return envelope?.Data ?? [];
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Subject service could not be reached.");
            return [];
        }
    }

    private sealed record Envelope<T>(T? Data);

    private sealed record AssetSummaryPayload(Guid Id, string? Name, string? Color, int? CoverScene, string? TemplateKey);

    private sealed record GoalSummaryPayload(Guid Id, string? Name, string? Color, int? CoverScene, string? TemplateKey);
}
