using System.Net.Http.Json;
using System.Text.Json;
using Andor.Accounts.Application.Planning;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Andor.Accounts.Infrastructure;

public sealed class AssetsServiceTypeLookup(HttpClient http) : IAssetTypeLookup
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlySet<Guid>> GetInvestmentAssetIdsAsync(
        Guid accountId,
        IReadOnlyCollection<Guid> assetIds,
        CancellationToken cancellationToken)
    {
        if (assetIds.Count == 0)
        {
            return new HashSet<Guid>();
        }

        try
        {
            using var response = await http.GetAsync(
                $"api/v1/accounts/{accountId}/assets?includeArchived=true",
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new HashSet<Guid>();
            }

            var envelope = await response.Content.ReadFromJsonAsync<DefaultEnvelope<List<AssetTypeRow>>>(Json, cancellationToken);
            var list = envelope?.Data;
            if (list is null || list.Count == 0)
            {
                return new HashSet<Guid>();
            }

            var wanted = assetIds.ToHashSet();
            // AssetType.Investment == 0
            return list.Where(a => a.Type == 0 && wanted.Contains(a.Id)).Select(a => a.Id).ToHashSet();
        }
        catch (HttpRequestException)
        {
            return new HashSet<Guid>();
        }
    }

    private sealed record DefaultEnvelope<T>(T? Data);
    private sealed record AssetTypeRow(Guid Id, int Type);
}

public sealed class TaskMovementRoleBackfillJob(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<TaskMovementRoleBackfillJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!string.Equals(configuration["Planning:RunTaskRoleBackfill"], "true", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var runner = scope.ServiceProvider.GetRequiredService<TaskMovementRoleBackfillRunner>();
            var updated = await runner.RunAsync(stoppingToken);
            logger.LogInformation("Task movement role backfill completed: {UpdatedCount} movement(s) updated.", updated);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Task movement role backfill failed.");
        }
    }
}
