using System.Collections.Concurrent;
using Andor.Assets.Application;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;

namespace Andor.Assets.Infrastructure;

public sealed class AssetAttachmentStorageOptions
{
    public const string SectionName = "Attachments";
    public string? ConnectionString { get; set; }
    public string ContainerName { get; set; } = "asset-attachments";
}

public sealed class AzureBlobAssetAttachmentStorage(IOptions<AssetAttachmentStorageOptions> options) : IAssetAttachmentStorage
{
    private readonly BlobContainerClient _container = new(options.Value.ConnectionString, options.Value.ContainerName);
    private int _created;

    private async Task<BlobContainerClient> ContainerAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _created, 1) == 0)
        {
            _ = await _container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
        }

        return _container;
    }

    public async Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken cancellationToken)
    {
        var blob = (await ContainerAsync(cancellationToken)).GetBlobClient(blobName);
        _ = await blob.UploadAsync(content, new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } },
            cancellationToken);
    }

    public async Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken)
    {
        var blob = (await ContainerAsync(cancellationToken)).GetBlobClient(blobName);
        if (!await blob.ExistsAsync(cancellationToken))
        {
            return null;
        }

        return await blob.OpenReadAsync(cancellationToken: cancellationToken);
    }

    public async Task DeleteAsync(string blobName, CancellationToken cancellationToken)
        => _ = await (await ContainerAsync(cancellationToken)).GetBlobClient(blobName).DeleteIfExistsAsync(cancellationToken: cancellationToken);
}

public sealed class InMemoryAssetAttachmentStorage : IAssetAttachmentStorage
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new();

    public async Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        _files[blobName] = buffer.ToArray();
    }

    public Task<Stream?> OpenReadAsync(string blobName, CancellationToken cancellationToken)
        => Task.FromResult<Stream?>(_files.TryGetValue(blobName, out var bytes) ? new MemoryStream(bytes, false) : null);

    public Task DeleteAsync(string blobName, CancellationToken cancellationToken)
    {
        _ = _files.TryRemove(blobName, out _);
        return Task.CompletedTask;
    }
}
