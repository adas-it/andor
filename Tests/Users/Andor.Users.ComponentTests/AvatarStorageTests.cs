using System.Net;
using System.Net.Http.Headers;
using Andor.Users.Application;
using Andor.Users.Infrastructure;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using SkiaSharp;

namespace Andor.Users.ComponentTests;

/// <summary>Where the pictures are kept and how a phone photo is turned upright.</summary>
public sealed class AvatarStorageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The few answers of the blob service that the storage relies on.</summary>
    private sealed class FakeBlobService : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _blobs = [];

        public List<HttpRequestMessage> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var path = request.RequestUri!.AbsolutePath;
            if (request.RequestUri.Query.Contains("restype=container"))
            {
                return Answer(HttpStatusCode.Created, []);
            }

            if (request.Method == HttpMethod.Put)
            {
                _blobs[path] = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
                return Answer(HttpStatusCode.Created, []);
            }

            if (request.Method == HttpMethod.Delete)
            {
                return Answer(_blobs.Remove(path) ? HttpStatusCode.Accepted : HttpStatusCode.NotFound, []);
            }

            return _blobs.TryGetValue(path, out var content)
                ? Answer(HttpStatusCode.OK, content)
                : Answer(HttpStatusCode.NotFound, []);
        }

        private static HttpResponseMessage Answer(HttpStatusCode status, byte[] content)
        {
            var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(content) };
            response.Headers.ETag = new EntityTagHeaderValue("\"1\"");
            response.Content.Headers.LastModified = DateTimeOffset.UnixEpoch;
            return response;
        }
    }

    [Fact]
    public async Task The_blob_storage_keeps_the_picture_in_a_private_container()
    {
        using var service = new FakeBlobService();
        using var http = new HttpClient(service);
        var storage = new AzureBlobAvatarStorage("UseDevelopmentStorage=true", "avatars",
            new BlobClientOptions { Transport = new HttpClientTransport(http) });

        storage.Available.Should().BeTrue();
        (await storage.ReadAsync("a/photo.jpg", Ct)).Should().BeNull();

        await storage.SaveAsync("a/photo.jpg", [1, 2, 3], Ct);
        (await storage.ReadAsync("a/photo.jpg", Ct)).Should().Equal(1, 2, 3);

        await storage.DeleteAsync("a/photo.jpg", Ct);
        (await storage.ReadAsync("a/photo.jpg", Ct)).Should().BeNull();

        service.Requests.Should().NotContain(x => x.Headers.Contains("x-ms-blob-public-access"));
    }

    [Fact]
    public async Task Without_a_storage_nothing_is_accepted()
    {
        var avatars = new AvatarService(new UnavailableAvatarStorage(), new AvatarImageProcessor());
        var id = Guid.NewGuid();

        (await avatars.UploadAsync(id, Stream.Null, 0, Ct)).Should().Be(AvatarUpload.Unavailable);
        (await avatars.GetAsync(id, thumb: false, Ct)).Should().BeNull();
        await avatars.RemoveAsync(id, Ct);

        var storage = new UnavailableAvatarStorage();
        (await storage.ReadAsync("x", Ct)).Should().BeNull();
        await storage.DeleteAsync("x", Ct);
        await FluentActions.Awaiting(() => storage.SaveAsync("x", [], Ct)).Should().ThrowAsync<NotSupportedException>();
    }

    [Fact]
    public async Task A_file_over_the_limit_is_refused()
    {
        var avatars = new AvatarService(new InMemoryAvatarStorage(), new AvatarImageProcessor());

        (await avatars.UploadAsync(Guid.NewGuid(), Stream.Null, AvatarService.MaxBytes + 1, Ct))
            .Should().Be(AvatarUpload.TooLarge);
    }

    /// <summary>A JPEG with red on the left and blue on the right, saying how the camera was held.</summary>
    private static byte[] PhonePhoto(byte orientation)
    {
        using var surface = SKSurface.Create(new SKImageInfo(200, 200));
        surface.Canvas.Clear(SKColors.Blue);
        using var red = new SKPaint { Color = SKColors.Red };
        surface.Canvas.DrawRect(0, 0, 100, 200, red);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        var jpeg = data.ToArray();

        byte[] exif =
        [
            0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8,
            0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0,
            0, 0, 0, 0,
        ];
        return [.. jpeg.Take(2), .. exif, .. jpeg.Skip(2)];
    }

    [Theory]
    [InlineData(1, "left")]
    [InlineData(2, "right")]
    [InlineData(3, "right")]
    [InlineData(4, "left")]
    [InlineData(5, "top")]
    [InlineData(6, "top")]
    [InlineData(7, "bottom")]
    [InlineData(8, "bottom")]
    public void A_phone_photo_is_turned_upright_and_loses_its_metadata(byte orientation, string redSide)
    {
        var photo = new AvatarImageProcessor().Process(PhonePhoto(orientation))!.Photo;

        using var bitmap = SKBitmap.Decode(photo);
        var (near, far) = (32, 224);
        var sides = new Dictionary<string, SKColor>
        {
            ["left"] = bitmap.GetPixel(near, 128),
            ["right"] = bitmap.GetPixel(far, 128),
            ["top"] = bitmap.GetPixel(128, near),
            ["bottom"] = bitmap.GetPixel(128, far),
        };
        sides[redSide].Red.Should().BeGreaterThan(200);
        sides[redSide].Blue.Should().BeLessThan(60);
        System.Text.Encoding.Latin1.GetString(photo).Should().NotContain("Exif");
    }
}
