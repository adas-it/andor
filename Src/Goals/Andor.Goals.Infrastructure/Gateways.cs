using System.Net.Http.Headers;
using System.Net.Http.Json;
using Andor.Goals.Application;
using Andor.Goals.Contracts;
using Microsoft.AspNetCore.Http;

namespace Andor.Goals.Infrastructure;

public sealed class AccountsGateway(HttpClient httpClient, IHttpContextAccessor httpContextAccessor) : IAccountsGateway
{
    /// <summary>The status of a movement that happened; a planned one is not progress yet.</summary>
    private const int Accomplished = 1;

    public async Task<PlanningAccessDto?> GetPlanningAccessAsync(Guid accountId, CancellationToken ct)
    {
        using var request = CreateRequest(HttpMethod.Get, $"v1/account/{accountId}/planning-access");
        using var response = await httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var envelope = await response.Content.ReadFromJsonAsync<DataEnvelope<PlanningAccessDto>>(ct);
        return envelope?.Data;
    }

    public async Task<IReadOnlyCollection<CategoryLinkSummaryDto>?> GetCategoryLinksAsync(Guid accountId, CancellationToken ct)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Get, $"v1/account/{accountId}/budget/links");
            using var response = await httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var envelope = await response.Content.ReadFromJsonAsync<DataEnvelope<CategoryLinksListPayload>>(ct);
            return envelope?.Data?.Links ?? [];
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<IReadOnlyCollection<GoalMovementOutput>?> GetGoalMovementsAsync(Guid accountId, Guid goalId, CancellationToken ct)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Get, $"v1/account/{accountId}/planning/goal-movements/{goalId}");
            using var response = await httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var envelope = await response.Content.ReadFromJsonAsync<DataEnvelope<GoalMovementsPayload>>(ct);
            var movements = envelope?.Data?.Movements ?? [];
            return movements
                .Where(m => m.Status?.Key is null or Accomplished)
                .Select(m => new GoalMovementOutput(
                    m.Id,
                    m.Description ?? string.Empty,
                    m.Value,
                    DateOnly.FromDateTime(m.Date),
                    m.SubCategory?.Id ?? Guid.Empty,
                    m.SubCategory?.Name ?? string.Empty,
                    m.Type?.Key ?? 0))
                .ToList();
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string uri)
    {
        var req = new HttpRequestMessage(method, uri);
        var auth = httpContextAccessor.HttpContext?.Request.Headers.Authorization.ToString();
        if (!string.IsNullOrWhiteSpace(auth) && AuthenticationHeaderValue.TryParse(auth, out var parsed))
        {
            req.Headers.Authorization = parsed;
        }

        return req;
    }

    private sealed record DataEnvelope<T>(T? Data);
    private sealed record CategoryLinksListPayload(IReadOnlyCollection<CategoryLinkSummaryDto>? Links);
    private sealed record GoalMovementsPayload(decimal TotalAmount, IReadOnlyCollection<AccountMovementPayload>? Movements);
    private sealed record AccountMovementPayload(
        Guid Id,
        string? Description,
        decimal Value,
        DateTime Date,
        AccountSubCategoryPayload? SubCategory,
        AccountKeyedPayload? Type,
        AccountKeyedPayload? Status);
    private sealed record AccountSubCategoryPayload(Guid Id, string? Name);
    private sealed record AccountKeyedPayload(int Key, string? Name);
}

public sealed class AssetsGateway(HttpClient httpClient, IHttpContextAccessor httpContextAccessor) : IAssetsGateway
{
    public async Task<IReadOnlyDictionary<Guid, AssetSnapshotDto>?> GetAssetsBatchAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> assetIds,
        CancellationToken ct)
    {
        if (assetIds.Count == 0)
        {
            return new Dictionary<Guid, AssetSnapshotDto>();
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"v1/account/{accountId}/assets/batch")
            {
                Content = JsonContent.Create(new { ids = assetIds })
            };

            var auth = httpContextAccessor.HttpContext?.Request.Headers.Authorization.ToString();
            if (!string.IsNullOrWhiteSpace(auth) && AuthenticationHeaderValue.TryParse(auth, out var parsed))
            {
                request.Headers.Authorization = parsed;
            }

            using var response = await httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var envelope = await response.Content.ReadFromJsonAsync<DataEnvelope<List<AssetSnapshotDto>>>(ct);
            return envelope?.Data?.ToDictionary(x => x.Id) ?? new Dictionary<Guid, AssetSnapshotDto>();
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private sealed record DataEnvelope<T>(T? Data);
}
