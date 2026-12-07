using System.Collections.Concurrent;
using Andor.Users.Application;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace Andor.Users.Infrastructure;

/// <summary>Private blob container; never a public URL.</summary>
public sealed class AzureBlobAvatarStorage(string connectionString, string containerName, BlobClientOptions? options = null)
    : IAvatarStorage
{
    private readonly BlobContainerClient _container = new(connectionString, containerName, options);
    private volatile bool _created;

    public bool Available => true;

    private async Task<BlobClient> BlobAsync(string name, CancellationToken cancellationToken)
    {
        if (!_created)
        {
            _ = await _container.CreateIfNotExistsAsync(PublicAccessType.None, cancellationToken: cancellationToken);
            _created = true;
        }

        return _container.GetBlobClient(name);
    }

    public async Task SaveAsync(string name, byte[] content, CancellationToken cancellationToken)
        => _ = await (await BlobAsync(name, cancellationToken)).UploadAsync(BinaryData.FromBytes(content),
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = "image/jpeg" } }, cancellationToken);

    public async Task<byte[]?> ReadAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            var blob = await BlobAsync(name, cancellationToken);
            return (await blob.DownloadContentAsync(cancellationToken)).Value.Content.ToArray();
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string name, CancellationToken cancellationToken)
        => _ = await (await BlobAsync(name, cancellationToken)).DeleteIfExistsAsync(cancellationToken: cancellationToken);
}

/// <summary>Development and tests: the pictures live only in the process.</summary>
public sealed class InMemoryAvatarStorage : IAvatarStorage
{
    private readonly ConcurrentDictionary<string, byte[]> _files = new();

    public bool Available => true;

    public Task SaveAsync(string name, byte[] content, CancellationToken cancellationToken)
    {
        _files[name] = content;
        return Task.CompletedTask;
    }

    public Task<byte[]?> ReadAsync(string name, CancellationToken cancellationToken)
        => Task.FromResult(_files.GetValueOrDefault(name));

    public Task DeleteAsync(string name, CancellationToken cancellationToken)
    {
        _ = _files.TryRemove(name, out _);
        return Task.CompletedTask;
    }
}

/// <summary>Production without the storage secret: refusing is better than losing the picture on the next restart.</summary>
public sealed class UnavailableAvatarStorage : IAvatarStorage
{
    public bool Available => false;

    public Task SaveAsync(string name, byte[] content, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<byte[]?> ReadAsync(string name, CancellationToken cancellationToken) => Task.FromResult<byte[]?>(null);

    public Task DeleteAsync(string name, CancellationToken cancellationToken) => Task.CompletedTask;
}
