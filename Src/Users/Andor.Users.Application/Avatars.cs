namespace Andor.Users.Application;

/// <summary>Private storage of the profile pictures: they are only served through the API.</summary>
public interface IAvatarStorage
{
    /// <summary>False when there is nowhere durable to keep a picture.</summary>
    bool Available { get; }

    Task SaveAsync(string name, byte[] content, CancellationToken cancellationToken);

    Task<byte[]?> ReadAsync(string name, CancellationToken cancellationToken);

    Task DeleteAsync(string name, CancellationToken cancellationToken);
}

/// <summary>The two sizes kept of a picture, both square JPEG without the metadata of the original.</summary>
public sealed record AvatarImages(byte[] Photo, byte[] Thumb);

public interface IAvatarImageProcessor
{
    /// <summary>Null when the content is not a JPEG, PNG or WebP picture of an acceptable size.</summary>
    AvatarImages? Process(byte[] upload);
}

public enum AvatarUpload
{
    Saved,
    TooLarge,
    NotAnImage,
    Unavailable,
}

public interface IAvatarService
{
    Task<AvatarUpload> UploadAsync(Guid userId, Stream content, long length, CancellationToken cancellationToken);

    Task<byte[]?> GetAsync(Guid userId, bool thumb, CancellationToken cancellationToken);

    Task RemoveAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>The picture of one user. Every operation takes the id of the caller, never one chosen by the client.</summary>
public sealed class AvatarService(IAvatarStorage storage, IAvatarImageProcessor images) : IAvatarService
{
    public const long MaxBytes = 5 * 1024 * 1024;

    private static readonly SemaphoreSlim Decoding = new(2, 2);

    private static string Name(Guid userId, bool thumb) => $"{userId:N}/{(thumb ? "thumb" : "photo")}.jpg";

    public async Task<AvatarUpload> UploadAsync(Guid userId, Stream content, long length, CancellationToken cancellationToken)
    {
        if (!storage.Available)
        {
            return AvatarUpload.Unavailable;
        }

        if (length > MaxBytes)
        {
            return AvatarUpload.TooLarge;
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        AvatarImages? processed;
        // decoding takes memory in proportion to the picture: a few at a time is enough for a small server
        await Decoding.WaitAsync(cancellationToken);
        try
        {
            processed = images.Process(buffer.ToArray());
        }
        finally
        {
            Decoding.Release();
        }

        if (processed is null)
        {
            return AvatarUpload.NotAnImage;
        }

        await storage.SaveAsync(Name(userId, thumb: false), processed.Photo, cancellationToken);
        await storage.SaveAsync(Name(userId, thumb: true), processed.Thumb, cancellationToken);
        return AvatarUpload.Saved;
    }

    public async Task<byte[]?> GetAsync(Guid userId, bool thumb, CancellationToken cancellationToken)
        => storage.Available ? await storage.ReadAsync(Name(userId, thumb), cancellationToken) : null;

    public async Task RemoveAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!storage.Available)
        {
            return;
        }

        await storage.DeleteAsync(Name(userId, thumb: false), cancellationToken);
        await storage.DeleteAsync(Name(userId, thumb: true), cancellationToken);
    }
}
