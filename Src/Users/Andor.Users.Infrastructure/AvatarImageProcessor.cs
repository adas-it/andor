using Andor.Users.Application;
using SkiaSharp;

namespace Andor.Users.Infrastructure;

/// <summary>
/// Redraws the upload as a square JPEG. Nothing of the original file is kept, so the metadata (such as where a phone
/// photo was taken) and anything hidden in it are gone.
/// </summary>
public sealed class AvatarImageProcessor : IAvatarImageProcessor
{
    public const int PhotoSize = 256;
    public const int ThumbSize = 64;

    /// <summary>A small file can still describe a huge picture: it is refused before being decoded.</summary>
    private const long MaxPixels = 50_000_000;

    public AvatarImages? Process(byte[] upload)
    {
        using var data = SKData.CreateCopy(upload);
        using var codec = SKCodec.Create(data);
        if (codec is null
            || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp)
            || (long)codec.Info.Width * codec.Info.Height > MaxPixels)
        {
            return null;
        }

        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null)
        {
            return null;
        }

        using var source = SKImage.FromBitmap(bitmap);
        return new AvatarImages(
            Square(source, codec.EncodedOrigin, PhotoSize, 85),
            Square(source, codec.EncodedOrigin, ThumbSize, 70));
    }

    private static byte[] Square(SKImage source, SKEncodedOrigin origin, int size, int quality)
    {
        var side = Math.Min(source.Width, source.Height);
        var crop = SKRect.Create((source.Width - side) / 2f, (source.Height - side) / 2f, side, side);

        using var surface = SKSurface.Create(new SKImageInfo(size, size));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.SetMatrix(Upright(origin, size / 2f));
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(source, crop, SKRect.Create(size, size), new SKSamplingOptions(SKCubicResampler.Mitchell), paint);

        using var image = surface.Snapshot();
        using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, quality);
        return encoded.ToArray();
    }

    /// <summary>The camera's orientation, applied around the centre of the square.</summary>
    private static SKMatrix Upright(SKEncodedOrigin origin, float center)
    {
        var (a, b, c, d) = origin switch
        {
            SKEncodedOrigin.TopRight => (-1, 0, 0, 1),
            SKEncodedOrigin.BottomRight => (-1, 0, 0, -1),
            SKEncodedOrigin.BottomLeft => (1, 0, 0, -1),
            SKEncodedOrigin.LeftTop => (0, 1, 1, 0),
            SKEncodedOrigin.RightTop => (0, -1, 1, 0),
            SKEncodedOrigin.RightBottom => (0, -1, -1, 0),
            SKEncodedOrigin.LeftBottom => (0, 1, -1, 0),
            _ => (1, 0, 0, 1),
        };
        return new SKMatrix(a, b, center - ((a + b) * center), c, d, center - ((c + d) * center), 0, 0, 1);
    }
}
