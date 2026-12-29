using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Assets.Application;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Andor.Assets.Infrastructure;

public sealed class AccountsGateway(HttpClient http, IHttpContextAccessor accessor, ILogger<AccountsGateway> logger)
    : IAccountsGateway
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Dictionary<Guid, PlanningAccess> _access = [];

    public async Task<PlanningAccess> GetAccessAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (_access.TryGetValue(accountId, out var cached))
        {
            return cached;
        }

        using var request = Request(HttpMethod.Get, $"v1/account/{accountId}/planning-access");
        var payload = await SendAsync<AccessPayload>(request, cancellationToken);
        var access = payload is null
            ? new PlanningAccess(false, false, false, Guid.Empty, "BRL", null)
            : new PlanningAccess(payload.IsMember, payload.CanView, payload.CanEdit, payload.BillingOwnerId, payload.Currency ?? "BRL", payload.AssetsMax);

        _access[accountId] = access;
        return access;
    }

    public async Task<IReadOnlyDictionary<Guid, AssetMovementSummary>> GetAssetMovementsAsync(
        Guid accountId, int year, IReadOnlyList<(Guid AssetId, DateOnly ValueDate)> assets, CancellationToken cancellationToken)
    {
        if (assets.Count == 0)
        {
            return new Dictionary<Guid, AssetMovementSummary>();
        }

        using var request = Request(HttpMethod.Post, $"v1/account/{accountId}/planning/asset-movements");
        request.Content = JsonContent.Create(new
        {
            year,
            assets = assets.Select(a => new { assetId = a.AssetId, valueDate = a.ValueDate }).ToList(),
        }, options: Json);

        var items = await SendAsync<List<AssetMovementSummary>>(request, cancellationToken) ?? [];
        return items.ToDictionary(x => x.AssetId);
    }

    public async Task<AccountsTransferResult?> CreateInvestmentTransferAsync(
        Guid accountId, Guid brokerId, string direction, decimal amount, DateOnly date, Guid? paymentMethodId, string? name, Guid transferId, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Post, $"v1/account/{accountId}/planning/transfers");
        request.Content = JsonContent.Create(new
        {
            brokerId,
            direction,
            amount,
            date = date.ToDateTime(TimeOnly.MinValue),
            paymentMethodId,
            name,
            transferId,
        }, options: Json);

        return await SendAsync<AccountsTransferResult>(request, cancellationToken);
    }

    public async Task<AccountsTransferResult?> UpdateInvestmentTransferAsync(
        Guid accountId, Guid transferId, Guid brokerId, string direction, decimal amount, DateOnly date, Guid? paymentMethodId, string? name, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Put, $"v1/account/{accountId}/planning/transfers/{transferId}");
        request.Content = JsonContent.Create(new
        {
            brokerId,
            direction,
            amount,
            date = date.ToDateTime(TimeOnly.MinValue),
            paymentMethodId,
            name,
            transferId,
        }, options: Json);

        return await SendAsync<AccountsTransferResult>(request, cancellationToken);
    }

    public async Task<bool> DeleteInvestmentTransferAsync(
        Guid accountId, Guid transferId, CancellationToken cancellationToken)
    {
        try
        {
            using var request = Request(HttpMethod.Delete, $"v1/account/{accountId}/planning/transfers/{transferId}");
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Accounts gateway DELETE {Path} returned {Status}", request.RequestUri, (int)response.StatusCode);
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Accounts gateway DELETE transfer {TransferId} failed", transferId);
            return false;
        }
    }

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        var header = accessor.HttpContext?.Request.Headers.Authorization.ToString();
        if (!string.IsNullOrWhiteSpace(header) && AuthenticationHeaderValue.TryParse(header, out var parsed))
        {
            request.Headers.Authorization = parsed;
        }

        return request;
    }

    private async Task<T?> SendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Accounts gateway {Method} {Path} returned {Status}", request.Method, request.RequestUri, (int)response.StatusCode);
                return default;
            }

            var envelope = await response.Content.ReadFromJsonAsync<Envelope<T>>(Json, cancellationToken);
            return envelope is not null ? envelope.Data : default;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Accounts gateway {Method} {Path} failed", request.Method, request.RequestUri);
            return default;
        }
    }

    private sealed record Envelope<T>(T? Data);

    private sealed record AccessPayload(bool IsMember, bool CanView, bool CanEdit, Guid BillingOwnerId, string? Currency, int? AssetsMax);
}
