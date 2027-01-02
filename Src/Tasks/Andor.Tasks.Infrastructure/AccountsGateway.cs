using System.Net.Http.Headers;
using System.Net.Http.Json;
using Andor.Tasks.Application;
using Andor.Tasks.Contracts;
using Microsoft.AspNetCore.Http;

namespace Andor.Tasks.Infrastructure;

public sealed class AccountsGateway(HttpClient httpClient, IHttpContextAccessor httpContextAccessor) : IAccountsGateway
{
    public async Task<PlanningAccessDto?> GetPlanningAccessAsync(Guid accountId, CancellationToken ct)
    {
        try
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
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<Guid?> CreateExpectedMovementAsync(Guid accountId, CreateExpectedMovementCommand command, CancellationToken ct)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Post, $"v1/account/{accountId}/planning/expected-movement");
            request.Content = JsonContent.Create(new
            {
                title = command.Description,
                dueDate = command.Date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                amount = command.Value,
                subCategoryId = command.SubCategoryId,
                paymentMethodId = command.PaymentMethodId,
                assetId = command.AssetId,
                goalId = command.GoalId,
                planningTaskId = command.PlanningTaskId,
                paid = command.Paid,
                paidByUserId = command.PaidByUserId
            });

            using var response = await httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var envelope = await response.Content.ReadFromJsonAsync<DataEnvelope<ExpectedMovementResponse>>(ct);
            return envelope?.Data?.MovementId;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<bool> UpdateExpectedMovementAsync(Guid accountId, Guid movementId, UpdateExpectedMovementCommand command, CancellationToken ct)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Put, $"v1/account/{accountId}/planning/expected-movement/{movementId}");
            request.Content = JsonContent.Create(new
            {
                title = command.Description,
                dueDate = command.Date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                amount = command.Value,
                subCategoryId = command.SubCategoryId,
                paymentMethodId = command.PaymentMethodId,
                assetId = command.AssetId,
                goalId = command.GoalId
            });
            using var response = await httpClient.SendAsync(request, ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async Task<bool> RealizeExpectedMovementAsync(Guid accountId, Guid movementId, RealizeExpectedMovementCommand command, CancellationToken ct)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Post, $"v1/account/{accountId}/planning/expected-movement/{movementId}/realize");
            request.Content = JsonContent.Create(new
            {
                amount = command.Amount,
                date = command.Date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                paidByUserId = command.PaidByUserId,
                planningTaskId = command.PlanningTaskId,
                assetId = command.AssetId,
                goalId = command.GoalId
            });
            using var response = await httpClient.SendAsync(request, ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async Task<bool> RevertExpectedMovementAsync(Guid accountId, Guid movementId, RevertExpectedMovementCommand command, CancellationToken ct)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Post, $"v1/account/{accountId}/planning/expected-movement/{movementId}/revert");
            request.Content = JsonContent.Create(new
            {
                unlinkOnly = command.UnlinkOnly,
                expectedAmount = command.ExpectedAmount,
                expectedDate = command.ExpectedDate?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)
            });
            using var response = await httpClient.SendAsync(request, ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async Task<bool> DeleteExpectedMovementAsync(Guid accountId, Guid movementId, CancellationToken ct)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Delete, $"v1/account/{accountId}/planning/expected-movement/{movementId}");
            using var response = await httpClient.SendAsync(request, ct);
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async Task<TaskMovementMatchOutput?> FindMatchingMovementAsync(Guid accountId, decimal amount, DateOnly dueDate, Guid subCategoryId, CancellationToken ct)
    {
        try
        {
            var url = $"v1/account/{accountId}/planning/movement-match?amount={amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}&date={dueDate:yyyy-MM-dd}&subCategoryId={subCategoryId}";
            using var request = CreateRequest(HttpMethod.Get, url);
            using var response = await httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var envelope = await response.Content.ReadFromJsonAsync<DataEnvelope<TaskMovementMatchOutput>>(ct);
            return envelope?.Data;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    public async Task<bool> IsMemberAsync(Guid accountId, Guid userId, CancellationToken ct)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Get, $"v1/account/{Uri.EscapeDataString(accountId.ToString())}/planning/members/{Uri.EscapeDataString(userId.ToString())}");
            using var response = await httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            var envelope = await response.Content.ReadFromJsonAsync<DataEnvelope<MemberResponse>>(ct);
            return envelope?.Data?.IsMember ?? false;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async Task<bool> MovementExistsAsync(Guid accountId, Guid movementId, CancellationToken ct)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Get, $"v1/account/{accountId}/financial-movement/{movementId}");
            using var response = await httpClient.SendAsync(request, ct);
            // a movement that does not exist may also be answered with no content
            return response.StatusCode == System.Net.HttpStatusCode.OK;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    public async Task<IReadOnlyCollection<ProjectMovementDto>?> GetProjectMovementsAsync(Guid accountId, Guid goalId, CancellationToken ct)
    {
        try
        {
            using var request = CreateRequest(HttpMethod.Get, $"v1/account/{accountId}/planning/goal-movements/{goalId}");
            using var response = await httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var envelope = await response.Content.ReadFromJsonAsync<DataEnvelope<GoalMovementsResponse>>(ct);
            return (envelope?.Data?.Movements ?? [])
                .Where(m => m.StatusCode == RealizedStatus)
                .Select(m => new ProjectMovementDto(m.Id, m.Value, m.Type?.Key ?? 0))
                .ToList();
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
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

    private const string RealizedStatus = "realized";

    private sealed record DataEnvelope<T>(T? Data);
    private sealed record GoalMovementsResponse(IReadOnlyCollection<LinkedMovementResponse>? Movements);
    private sealed record LinkedMovementResponse(Guid Id, decimal Value, string? StatusCode, KeyedResponse? Type);
    private sealed record KeyedResponse(int Key);
    private sealed record MemberResponse(bool IsMember);
    private sealed record ExpectedMovementResponse(Guid MovementId);
}
