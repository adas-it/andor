using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Chat.Application;
using Andor.Chat.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Andor.Chat.Infrastructure;

/// <summary>
/// Calls Accounts with the caller's own token (header, or <c>access_token</c> of the hub's query string), so the
/// membership and role permissions are decided where they live. One <c>chat-access</c> call per account per scope.
/// </summary>
public sealed class AccountsGateway(HttpClient http, IHttpContextAccessor accessor, ChatCallerContext caller, ILogger<AccountsGateway> logger)
    : IAccountsGateway
{
    public const string ClientName = "accounts";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Dictionary<Guid, AccessPayload> _access = [];

    public async Task<ChatAccess> AccessAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var access = await LoadAsync(accountId, cancellationToken);
        return new ChatAccess(access.IsMember, access.CanView, access.CanWrite);
    }

    public async Task<IReadOnlyList<ChatMember>> MembersAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var access = await LoadAsync(accountId, cancellationToken);
        return access.Members
            .Where(m => Guid.TryParse(m.UserId, out _))
            .Select(m => new ChatMember(Guid.Parse(m.UserId), m.Name ?? string.Empty, m.Initials ?? string.Empty))
            .ToList();
    }

    public async Task<IReadOnlyDictionary<Guid, ChatMovementOutput>> MovementsAsync(Guid accountId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, ChatMovementOutput>();
        }

        using var request = Request(HttpMethod.Post, $"v1/account/{accountId}/financial-movement/summaries");
        request.Content = JsonContent.Create(new { ids }, options: Json);
        var movements = await SendAsync<List<MovementPayload>>(request, cancellationToken) ?? [];
        return movements.ToDictionary(m => m.Id, ToOutput);
    }

    public async Task<JsonElement?> PickerAsync(Guid accountId, string? q, int days, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Get,
            $"v1/account/{accountId}/financial-movement/picker?days={days}&q={Uri.EscapeDataString(q ?? string.Empty)}");
        return await SendAsync<JsonElement?>(request, cancellationToken);
    }

    private async Task<AccessPayload> LoadAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (_access.TryGetValue(accountId, out var cached))
        {
            return cached;
        }

        using var request = Request(HttpMethod.Get, $"v1/account/{accountId}/chat-access");
        var access = await SendAsync<AccessPayload>(request, cancellationToken) ?? AccessPayload.None;
        _access[accountId] = access;
        return access;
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

    private async Task<T?> SendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Accounts answered {Status} to {Method} {Path}.", (int)response.StatusCode, request.Method,
                    request.RequestUri?.AbsolutePath);
                return default;
            }

            var envelope = await response.Content.ReadFromJsonAsync<Envelope<T>>(Json, cancellationToken);
            return envelope is null ? default : envelope.Data;
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Accounts could not be reached.");
            return default;
        }
    }

    private static ChatMovementOutput ToOutput(MovementPayload m)
        => new(
            m.Id.ToString(),
            m.Name ?? string.Empty,
            m.Value,
            m.Kind ?? "expense",
            m.Date.ToString("yyyy-MM-dd"),
            m.Category?.Name,
            m.Category?.Icon,
            m.Category?.Color,
            m.SubCategory?.Name,
            m.PaymentMethod?.Name,
            m.DeletedAt is not null,
            m.CreatedBy?.UserId);

    private sealed record Envelope<T>(T? Data);

    private sealed record AccessPayload(bool IsMember, bool CanView, bool CanWrite, List<MemberPayload> Members)
    {
        public static readonly AccessPayload None = new(false, false, false, []);
    }

    private sealed record MemberPayload(string UserId, string? Name, string? Initials);

    private sealed record NamedPayload(string? Id, string? Name, string? Icon, string? Color);

    private sealed record CreatorPayload(string? UserId);

    private sealed record MovementPayload(
        Guid Id,
        string? Name,
        decimal Value,
        string? Kind,
        DateTime Date,
        NamedPayload? Category,
        NamedPayload? SubCategory,
        NamedPayload? PaymentMethod,
        CreatorPayload? CreatedBy,
        DateTime? DeletedAt);
}
