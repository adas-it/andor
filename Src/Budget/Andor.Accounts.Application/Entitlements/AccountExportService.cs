using Andor.Accounts.Application.Movements;
using Andor.Accounts.Contracts.Accounts.Responses;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.Caching.Memory;

namespace Andor.Accounts.Application.Entitlements;

/// <summary>Builds the .xlsx of every movement (hidden ones included), categories and budgets of an account.</summary>
public interface IAccountExporter
{
    Task<byte[]> ExportAsync(Guid accountId, CancellationToken cancellationToken);
}

/// <summary><c>Status</c>: ready (download at <c>Url</c>, this API, valid 15 min).</summary>
public sealed record AccountExportOutput(string Status, string? Url, string? FileName, DateTime? ExpiresAt);

public interface IAccountExportService
{
    Task<ApplicationResult<AccountExportOutput?>> ExportAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>The file of a ready export of this account, or null (unknown or expired).</summary>
    Task<(Stream Content, string FileName)?> OpenAsync(Guid accountId, Guid exportId, CancellationToken cancellationToken);
}

/// <summary>
/// Data portability (spec avisos-limite §1d), distinct from the <c>reports.export</c> feature: always free, every movement
/// including the ones out of the plan's history. One export per account every 10 minutes; the file is kept 15 minutes.
/// </summary>
public sealed class AccountExportService(IAccountExporter exporter, IAttachmentStorage storage, IMemoryCache cache, TimeProvider clock)
    : IAccountExportService
{
    public static readonly TimeSpan Throttle = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(15);

    private static string ThrottleKey(Guid accountId) => $"export:throttle:{accountId}";

    private static string FileKey(Guid accountId, Guid exportId) => $"export:file:{accountId}:{exportId}";

    public async Task<ApplicationResult<AccountExportOutput?>> ExportAsync(Guid accountId, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(ThrottleKey(accountId), out _))
        {
            return ApplicationResult<AccountExportOutput?>.Failure([AccountErrors.ExportThrottled()]);
        }

        cache.Set(ThrottleKey(accountId), true, Throttle);
        var now = clock.GetUtcNow().UtcDateTime;
        var exportId = Guid.NewGuid();
        var fileName = $"movimentos-{now:yyyy-MM-dd}.xlsx";
        var blob = $"exports/{accountId}/{exportId:N}.xlsx";
        var bytes = await exporter.ExportAsync(accountId, cancellationToken);
        using (var stream = new MemoryStream(bytes, false))
        {
            await storage.UploadAsync(blob, stream, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", cancellationToken);
        }

        var expires = now.Add(LinkLifetime);
        cache.Set(FileKey(accountId, exportId), (Blob: blob, FileName: fileName), LinkLifetime);
        return ApplicationResult<AccountExportOutput?>.Success(Data: new AccountExportOutput("ready",
            $"/accounts/v1/account/{accountId}/export/{exportId}", fileName, expires));
    }

    public async Task<(Stream Content, string FileName)?> OpenAsync(Guid accountId, Guid exportId, CancellationToken cancellationToken)
    {
        if (!cache.TryGetValue(FileKey(accountId, exportId), out (string Blob, string FileName) file))
        {
            return null;
        }

        var stream = await storage.OpenReadAsync(file.Blob, cancellationToken);
        return stream is null ? null : (stream, file.FileName);
    }
}
