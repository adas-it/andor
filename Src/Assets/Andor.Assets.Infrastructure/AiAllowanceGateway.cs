using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.Assets.Application.Import;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Andor.Assets.Infrastructure;

/// <summary>The AI quota lives in Accounts and is asked with the person's own token.</summary>
public sealed class AiAllowanceGateway(HttpClient http, IHttpContextAccessor accessor, ILogger<AiAllowanceGateway> logger) : IAiAllowanceGateway
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AiAllowance?> GetAsync(Guid accountId, CancellationToken cancellationToken)
    {
        try
        {
            using var request = Request(HttpMethod.Get, accountId);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("AI quota of account {AccountId} not available: {Status}", accountId, (int)response.StatusCode);
                return null;
            }

            return (await response.Content.ReadFromJsonAsync<Envelope>(Json, cancellationToken))?.Data;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "AI quota of account {AccountId} not available", accountId);
            return null;
        }
    }

    /// <summary>Not cancelled with the request: the tokens were already spent. A failure never loses the reading.</summary>
    public async Task RecordAsync(Guid accountId, AiTokenUse use, bool charged)
    {
        try
        {
            using var request = Request(HttpMethod.Post, accountId);
            request.Content = JsonContent.Create(new { model = use.Model, inputTokens = use.Input, outputTokens = use.Output, charged }, options: Json);
            using var response = await http.SendAsync(request, CancellationToken.None);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogError("AI use of account {AccountId} was not recorded: {Status}", accountId, (int)response.StatusCode);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AI use of account {AccountId} was not recorded", accountId);
        }
    }

    private HttpRequestMessage Request(HttpMethod method, Guid accountId)
    {
        var request = new HttpRequestMessage(method, $"v1/account/{accountId}/planning/ai-usage");
        if (AuthenticationHeaderValue.TryParse(accessor.HttpContext?.Request.Headers.Authorization.ToString(), out var token))
        {
            request.Headers.Authorization = token;
        }

        return request;
    }

    private sealed record Envelope(AiAllowance? Data);
}
