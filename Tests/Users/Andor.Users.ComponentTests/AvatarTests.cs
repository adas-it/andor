using System.Net;
using System.Net.Http.Headers;
using Andor.ComponentTests.Common;
using System.Net.Http.Json;
using Andor.Users.Application;
using Andor.Users.Domain.Users;
using Andor.Users.Infrastructure;
using Andor.Users.Domain.Users.Repositories;
using Andor.Foundation.Domain.ValuesObjects;
using Andor.Shared.Lookups;
using Microsoft.Extensions.DependencyInjection;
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

    private HttpClient SignedIn(Guid userId)
    {
        var client = factory.CreateClient();
        client.SetTestUser(new TestUser(userId, "User"));
        return client;
    }

    private async Task<(Guid Id, string Email, HttpClient Client)> PersonWithPictureAsync()
    {
        var id = Guid.NewGuid();
        var email = $"{id:N}@example.com";
        using (var scope = factory.Services.CreateScope())
        {
            var (result, user) = await User.NewAsync(
                id,
                new Email(email),
                "Ana",
                "Silva",
                Currency.GetAll()[0].Id,
                Language.GetAll()[0].Id,
                false,
                true,
                true,
                scope.ServiceProvider.GetRequiredService<IUserValidator>(),
                Ct);
            result.IsSuccess.Should().BeTrue();
            await scope.ServiceProvider.GetRequiredService<ICommandsUserRepository>().PersistAsync(user!, Ct);
        }

        var client = SignedIn(id);
        (await UploadAsync(client, Picture(100, 100))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        return (id, email, client);
    }

    private static async Task<HttpStatusCode> SearchAsync(HttpClient client, string email)
        => (await client.PostAsJsonAsync("v1/users/avatar/search", new { email }, Ct)).StatusCode;

    [Fact]
    public async Task The_thumbnail_is_only_seen_by_others_after_its_owner_turns_it_on()
    {
        var owner = await PersonWithPictureAsync();
        var other = SignedIn();
        var thumbUrl = $"v1/users/{owner.Id}/avatar/thumb";

        (await other.GetAsync(thumbUrl, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await SearchAsync(other, owner.Email)).Should().Be(HttpStatusCode.NoContent);

        (await owner.Client.PutAsJsonAsync($"{Url}/sharing", new { publicThumb = true }, Ct)).StatusCode
            .Should().Be(HttpStatusCode.NoContent);

        (await ReadAsync(other, thumbUrl)).Width.Should().Be(AvatarImageProcessor.ThumbSize);
        (await SearchAsync(other, owner.Email)).Should().Be(HttpStatusCode.OK);
        (await other.GetAsync(Url, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task After_ten_searches_no_picture_is_shown_any_more()
    {
        var owner = await PersonWithPictureAsync();
        await owner.Client.PutAsJsonAsync($"{Url}/sharing", new { publicThumb = true }, Ct);
        var callerId = Guid.NewGuid();
        var caller = SignedIn(callerId);

        for (var i = 0; i < PublicThumbService.MaxSearches - 1; i++)
        {
            (await SearchAsync(caller, $"nobody{i}@example.com")).Should().Be(HttpStatusCode.NoContent);
        }

        (await SearchAsync(caller, owner.Email)).Should().Be(HttpStatusCode.OK);
        (await SearchAsync(caller, owner.Email)).Should().Be(HttpStatusCode.NoContent);
        // the limit is stored: a new session does not reset it
        (await SearchAsync(SignedIn(callerId), owner.Email)).Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task What_is_not_a_picture_is_refused()
    {
        var response = await UploadAsync(SignedIn(), "<svg onload=alert(1)>"u8.ToArray());

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
