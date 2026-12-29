using System.Net.Http.Headers;
using System.Net.Http.Json;
using Andor.Tasks.Application;
using Andor.Tasks.Domain;
using Microsoft.AspNetCore.Http;

namespace Andor.Tasks.Infrastructure;

public sealed class AssetsGateway(HttpClient httpClient, IHttpContextAccessor httpContextAccessor) : IAssetsGateway
{
    public async Task<Dictionary<(PlanSubjectType SubjectType, Guid SubjectId), decimal>> GetLinkedPartTotalsBySubjectAsync(
        Guid accountId, CancellationToken ct)
    {
        var result = new Dictionary<(PlanSubjectType, Guid), decimal>();
        try
        {
            using var request = CreateRequest(HttpMethod.Get, $"v1/account/{accountId}/parts/by-subject");
            using var response = await httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                return result;
            }

            var envelope = await response.Content.ReadFromJsonAsync<DataEnvelope<List<SubjectPartDto>>>(ct);
            if (envelope?.Data is null)
            {
                return result;
            }

            foreach (var item in envelope.Data)
            {
                var subjectType = (PlanSubjectType)item.SubjectType;
                var key = (subjectType, item.SubjectId);
                result[key] = result.GetValueOrDefault(key, 0m) + item.Value;
            }
        }
        catch (HttpRequestException)
        {
            // Fault-tolerant: plan summaries degrade gracefully if Assets service is temporarily unavailable.
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
        }

        return result;
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string relativeUrl)
    {
        var request = new HttpRequestMessage(method, relativeUrl);
        var auth = httpContextAccessor.HttpContext?.Request.Headers.Authorization.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(auth) && AuthenticationHeaderValue.TryParse(auth, out var header))
        {
            request.Headers.Authorization = header;
        }

        return request;
    }

    private sealed record DataEnvelope<T>(T? Data);
    private sealed record SubjectPartDto(int SubjectType, Guid SubjectId, decimal Value);
}
