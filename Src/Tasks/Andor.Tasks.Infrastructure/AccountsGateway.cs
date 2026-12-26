using System.Net.Http.Headers;
using System.Net.Http.Json;
using Andor.Tasks.Application;
using Microsoft.AspNetCore.Http;

namespace Andor.Tasks.Infrastructure;

public sealed class AccountsGateway(HttpClient httpClient, IHttpContextAccessor httpContextAccessor) : IAccountsGateway
{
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

    public async Task<Guid?> CreateExpectedMovementAsync(Guid accountId, CreateExpectedMovementCommand command, CancellationToken ct)
    {
        using var request = CreateRequest(HttpMethod.Post, $"v1/account/{accountId}/planning/expected-movement");
        request.Content = JsonContent.Create(new
        {
            title = command.Description,
            dueDate = command.Date,
            amount = command.Value,
            subCategoryId = command.SubCategoryId,
            paymentMethodId = command.PaymentMethodId,
            assetId = command.AssetId,
            goalId = command.GoalId
        });

        using var response = await httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var envelope = await response.Content.ReadFromJsonAsync<DataEnvelope<ExpectedMovementResponse>>(ct);
        return envelope?.Data?.MovementId;
    }

    public async Task<bool> MovementExistsAsync(Guid accountId, Guid movementId, CancellationToken ct)
    {
        using var request = CreateRequest(HttpMethod.Get, $"v1/account/{accountId}/financial-movement/{movementId}");
        using var response = await httpClient.SendAsync(request, ct);
        // a movement that does not exist may also be answered with no content
        return response.StatusCode == System.Net.HttpStatusCode.OK;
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
    private sealed record ExpectedMovementResponse(Guid MovementId);
}
