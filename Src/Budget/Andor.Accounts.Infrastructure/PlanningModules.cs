using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Application.Planning;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Infrastructure;

/// <summary>See <see cref="IPlanningModules"/>. The address of each service comes from <see cref="BaseAddress"/>.</summary>
public sealed class PlanningModules(
    IHttpClientFactory clients,
    IConfiguration configuration,
    IHttpContextAccessor accessor,
    ILogger<PlanningModules> logger) : IPlanningModules
{
    public const string ClientName = "planning-modules";

    private const string GatewayMcpPath = "/accounts/mcp";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<PlanningAnswer<T>> GetAsync<T>(PlanningModule module, Guid accountId, string path, CancellationToken cancellationToken)
        => SendAsync<T>(HttpMethod.Get, module, accountId, path, null, cancellationToken);

    public Task<PlanningAnswer<T>> PostAsync<T>(PlanningModule module, Guid accountId, string path, object? body, CancellationToken cancellationToken)
        => SendAsync<T>(HttpMethod.Post, module, accountId, path, body ?? new { }, cancellationToken);

    /// <summary>
    /// <c>Tasks:BaseUrl</c>, <c>Assets:BaseUrl</c> and <c>Goals:BaseUrl</c> when set; else through the gateway of
    /// <c>Mcp:PublicUrl</c> (https://gateway/accounts/mcp gives https://gateway/tasks/); else the name in Aspire.
    /// </summary>
    public static Uri BaseAddress(IConfiguration configuration, PlanningModule module)
    {
        var name = module.ToString();
        if (configuration[$"{name}:BaseUrl"] is { } configured && !string.IsNullOrWhiteSpace(configured))
        {
            return new Uri($"{configured.Trim().TrimEnd('/')}/");
        }

        var segment = name.ToLowerInvariant();
        var gateway = configuration["Mcp:PublicUrl"]?.Trim().TrimEnd('/');
        return gateway?.EndsWith(GatewayMcpPath, StringComparison.OrdinalIgnoreCase) == true
            ? new Uri($"{gateway[..^GatewayMcpPath.Length]}/{segment}/")
            : new Uri($"https+http://{segment}-service/");
    }

    private async Task<PlanningAnswer<T>> SendAsync<T>(HttpMethod method, PlanningModule module, Guid accountId, string path, object? body,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(method, new Uri(BaseAddress(configuration, module), $"v1/account/{accountId}/{path}"));
            if (AuthenticationHeaderValue.TryParse(accessor.HttpContext?.Request.Headers.Authorization.ToString(), out var token))
            {
                request.Headers.Authorization = token;
            }

            if (body is not null)
            {
                request.Content = JsonContent.Create(body, options: Json);
            }

            using var response = await clients.CreateClient(ClientName).SendAsync(request, cancellationToken);
            return await ReadAsync<T>(module, method, response, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException
                                          || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(exception, "{Module} did not answer {Method} for account {AccountId}.", module, method, accountId);
            return PlanningAnswer<T>.Of(PlanningCallStatus.Unavailable);
        }
    }

    private async Task<PlanningAnswer<T>> ReadAsync<T>(PlanningModule module, HttpMethod method, HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        switch (response.StatusCode)
        {
            case HttpStatusCode.NoContent:
                return PlanningAnswer<T>.Of(PlanningCallStatus.Ok);
            case HttpStatusCode.Forbidden:
                return PlanningAnswer<T>.Of(PlanningCallStatus.NoAccess);
            case HttpStatusCode.NotFound:
                return PlanningAnswer<T>.Of(PlanningCallStatus.NotFound);
            case HttpStatusCode.OK or HttpStatusCode.BadRequest or HttpStatusCode.Conflict:
                var envelope = await response.Content.ReadFromJsonAsync<Envelope<T>>(Json, cancellationToken);
                var errors = Messages(envelope?.Errors);
                return response.IsSuccessStatusCode && errors.Count == 0
                    ? new(PlanningCallStatus.Ok, envelope is null ? default : envelope.Data, [], Messages(envelope?.Warnings))
                    : new(PlanningCallStatus.Refused, default, errors, []);
            default:
                logger.LogWarning("{Module} answered {Status} to {Method}.", module, (int)response.StatusCode, method);
                return PlanningAnswer<T>.Of(PlanningCallStatus.Unavailable);
        }
    }

    private static List<string> Messages(IReadOnlyList<Message>? messages)
        => [.. (messages ?? []).Select(m => m.Text).OfType<string>()];

    private sealed record Envelope<T>(T? Data, IReadOnlyList<Message>? Errors, IReadOnlyList<Message>? Warnings);

    private sealed record Message([property: System.Text.Json.Serialization.JsonPropertyName("message")] string? Text);
}
