using System.Net;
using System.Net.Http.Headers;
using Andor.ComponentTests.Common;
using Andor.Users.Infrastructure;
using SkiaSharp;

namespace Andor.Users.ComponentTests;

/// <summary>The profile picture: v1/users/me/avatar, always of the user of the token.</summary>
public sealed class AvatarTests(UsersApiFactory factory) : IClassFixture<UsersApiFactory>
{
    private const string Url = "v1/users/me/avatar";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient SignedIn()
    {
        var client = factory.CreateClient();
        client.SetTestUser(new TestUser(Guid.NewGuid(), "User"));
        return client;
    }

    private static byte[] Picture(int width, int height, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.Teal);
        using var image = surface.Snapshot();
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    private static Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] content)
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return client.PutAsync(Url, new MultipartFormDataContent { { file, "file", "me.png" } }, Ct);
    }

    private static async Task<(int Width, int Height, SKEncodedImageFormat Format)> ReadAsync(HttpClient client, string url)
    {
        using var data = SKData.CreateCopy(await client.GetByteArrayAsync(url, Ct));
        using var codec = SKCodec.Create(data);
        return (codec.Info.Width, codec.Info.Height, codec.EncodedFormat);
    }

    [Fact]
    public async Task My_picture_is_kept_as_a_square_jpeg_in_two_sizes_and_can_be_removed()
    {
        var client = SignedIn();
        (await client.GetAsync(Url, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await UploadAsync(client, Picture(900, 500))).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await ReadAsync(client, Url)).Should().Be((AvatarImageProcessor.PhotoSize, AvatarImageProcessor.PhotoSize, SKEncodedImageFormat.Jpeg));
        (await ReadAsync(client, $"{Url}?size=thumb")).Width.Should().Be(AvatarImageProcessor.ThumbSize);

        (await client.DeleteAsync(Url, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync(Url, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Another_user_does_not_see_it()
    {
        var owner = SignedIn();
        await UploadAsync(owner, Picture(100, 100));

        (await SignedIn().GetAsync(Url, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var anonymous = factory.CreateClient();
        anonymous.SetAnonymous();
        (await anonymous.GetAsync(Url, Ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task What_is_not_a_picture_is_refused()
    {
        var response = await UploadAsync(SignedIn(), "<svg onload=alert(1)>"u8.ToArray());

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
