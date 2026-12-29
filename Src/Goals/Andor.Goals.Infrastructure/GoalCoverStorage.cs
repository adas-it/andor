using System.Collections.Concurrent;
using Andor.Goals.Application;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;

namespace Andor.Goals.Infrastructure;

public sealed class GoalCoverStorageOptions
{
    public const string SectionName = "Attachments";
    public string? ConnectionString { get; set; }
    public string ContainerName { get; set; } = "goal-covers";
}

public sealed class AzureBlobGoalCoverStorage(IOptions<GoalCoverStorageOptions> options) : IGoalCoverStorage
{
    private readonly BlobContainerClient _container = new(options.Value.ConnectionString, options.Value.ContainerName);
    private int _created;

    private async Task<BlobContainerClient> ContainerAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _created, 1) == 0)
        {
            _ = await _container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: ct);
        }

        return _container;
    }

    public async Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken ct)
    {
        var blob = (await ContainerAsync(ct)).GetBlobClient(blobName);
        _ = await blob.UploadAsync(content, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } }, ct);
    }

    public async Task<Stream?> OpenReadAsync(string blobName, CancellationToken ct)
    {
        var blob = (await ContainerAsync(ct)).GetBlobClient(blobName);
        if (!await blob.ExistsAsync(ct))
        {
            return null;
        }

        return await blob.OpenReadAsync(cancellationToken: ct);
    }

    public async Task DeleteAsync(string blobName, CancellationToken ct)
        => _ = await (await ContainerAsync(ct)).GetBlobClient(blobName).DeleteIfExistsAsync(cancellationToken: ct);
}

public sealed class InMemoryGoalCoverStorage : IGoalCoverStorage
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new();

    public async Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        _files[blobName] = buffer.ToArray();
    }

    public Task<Stream?> OpenReadAsync(string blobName, CancellationToken ct)
        => Task.FromResult<Stream?>(_files.TryGetValue(blobName, out var bytes) ? new MemoryStream(bytes, false) : null);

    public Task DeleteAsync(string blobName, CancellationToken ct)
    {
        _ = _files.TryRemove(blobName, out _);
        return Task.CompletedTask;
    }
}
