using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Andor.Communications.Application.Channels;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Application.Notifications;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.PushDevices;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Infrastructure;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Lib.Net.Http.WebPush;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Andor.Communications.ComponentTests;

/// <summary>Push notices: the devices a person registers and what is sent to them.</summary>
public sealed class PushDevicesTests(CommunicationsApiFactory factory) : IClassFixture<CommunicationsApiFactory>
{
    private const string Url = "v1/push";
    private const string Fcm = "https://fcm.googleapis.com/fcm/send/";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (string Public, string Private) NewKeys()
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var parameters = key.ExportParameters(includePrivateParameters: true);
        byte[] point = [4, .. parameters.Q.X!, .. parameters.Q.Y!];
        return (Base64Url.EncodeToString(point), Base64Url.EncodeToString(parameters.D!));
    }

    private static PushDeviceInput NewDevice(string? endpoint = null)
        => new(endpoint ?? Fcm + Guid.NewGuid().ToString("N"), NewKeys().Public, Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)));

    private (HttpClient Client, Guid UserId) SignedIn()
    {
        var userId = Guid.NewGuid();
        var client = factory.CreateClient();
        client.SetTestUser(new TestUser(userId, "User"));
        return (client, userId);
    }

    private async Task<IReadOnlyList<PushDevice>> DevicesOfAsync(Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ICommandsPushDeviceRepository>().GetByRecipientAsync(RecipientId.Load(userId), Ct);
    }

    [Fact]
    public async Task Without_keys_push_is_reported_as_off()
    {
        var (client, _) = SignedIn();
        var settings = await client.GetFromJsonAsync<DefaultResponse<PushSettingsOutput>>(Url, Ct);
        settings!.Data!.PublicKey.Should().BeNull();
    }

    [Fact]
    public async Task A_device_is_registered_once_and_removed_only_by_its_owner()
    {
        var (client, userId) = SignedIn();
        var device = NewDevice();

        (await client.PutAsJsonAsync($"{Url}/devices", device, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PutAsJsonAsync($"{Url}/devices", device, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DevicesOfAsync(userId)).Should().ContainSingle();

        var (stranger, _) = SignedIn();
        await stranger.PostAsJsonAsync($"{Url}/devices/remove", new PushDeviceRemovalInput(device.Endpoint), Ct);
        (await DevicesOfAsync(userId)).Should().ContainSingle();

        await client.PostAsJsonAsync($"{Url}/devices/remove", new PushDeviceRemovalInput(device.Endpoint), Ct);
        (await DevicesOfAsync(userId)).Should().BeEmpty();
    }

    [Fact]
    public async Task Another_person_on_the_same_device_takes_it_over()
    {
        var (first, firstId) = SignedIn();
        var (second, secondId) = SignedIn();
        var device = NewDevice();
        await first.PutAsJsonAsync($"{Url}/devices", device, Ct);

        await second.PutAsJsonAsync($"{Url}/devices", device, Ct);

        (await DevicesOfAsync(firstId)).Should().BeEmpty();
        (await DevicesOfAsync(secondId)).Should().ContainSingle();
    }

    [Theory]
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("http://fcm.googleapis.com/fcm/send/x")]
    [InlineData("https://fcm.googleapis.com.evil.example/x")]
    [InlineData("https://fcm.googleapis.com:8443/x")]
    [InlineData("https://evilpush.apple.com.example/x")]
    [InlineData("")]
    public async Task An_address_that_is_not_a_push_service_is_refused(string endpoint)
    {
        var (client, userId) = SignedIn();
        (await client.PutAsJsonAsync($"{Url}/devices", NewDevice(endpoint), Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DevicesOfAsync(userId)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("https://web.push.apple.com/abc")]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc")]
    [InlineData("https://db5p.notify.windows.com/w/?token=abc")]
    public async Task The_push_services_of_the_browsers_are_accepted_but_not_broken_keys(string endpoint)
    {
        var (client, _) = SignedIn();
        var device = NewDevice(endpoint + Guid.NewGuid().ToString("N"));
        (await client.PutAsJsonAsync($"{Url}/devices", device with { P256dh = "not a key" }, Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PutAsJsonAsync($"{Url}/devices", device, Ct)).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Only_the_newest_devices_are_kept()
    {
        var (client, userId) = SignedIn();
        for (var i = 0; i < PushDeviceService.MaxDevices + 2; i++)
        {
            await client.PutAsJsonAsync($"{Url}/devices", NewDevice(), Ct);
        }

        (await DevicesOfAsync(userId)).Should().HaveCount(PushDeviceService.MaxDevices);
    }

    [Fact]
    public async Task A_push_is_encrypted_and_signed_and_forgets_the_devices_that_are_gone()
    {
        var (client, userId) = SignedIn();
        var alive = NewDevice(Fcm + "alive" + Guid.NewGuid().ToString("N"));
        var gone = NewDevice(Fcm + "gone" + Guid.NewGuid().ToString("N"));
        await client.PutAsJsonAsync($"{Url}/devices", alive, Ct);
        await client.PutAsJsonAsync($"{Url}/devices", gone, Ct);
        var service = new FakePushService(url => url.Contains("/gone") ? HttpStatusCode.Gone : HttpStatusCode.Created);

        var delivered = await SendAsync(service, userId);

        delivered.Should().Be(1);
        (await DevicesOfAsync(userId)).Select(d => d.Endpoint).Should().Equal(alive.Endpoint);
        var request = service.Requests.Single(r => r.Url == alive.Endpoint);
        request.Authorization.Should().StartWith("vapid ");
        request.Encoding.Should().Be("aes128gcm");
        System.Text.Encoding.UTF8.GetString(request.Body).Should().NotContain("school");
    }

    [Fact]
    public async Task When_no_device_accepts_it_for_a_passing_reason_the_delivery_can_be_retried()
    {
        var (client, userId) = SignedIn();
        await client.PutAsJsonAsync($"{Url}/devices", NewDevice(), Ct);

        var send = () => SendAsync(new FakePushService(_ => HttpStatusCode.ServiceUnavailable), userId);

        await send.Should().ThrowAsync<InvalidOperationException>();
        (await DevicesOfAsync(userId)).Should().ContainSingle();
        (await SendAsync(new FakePushService(_ => HttpStatusCode.Created), Guid.NewGuid())).Should().Be(0);
    }

    private async Task<int> SendAsync(FakePushService service, Guid userId)
    {
        var (publicKey, privateKey) = NewKeys();
        using var scope = factory.Services.CreateScope();
        var provider = new WebPushProvider(
            new PushServiceClient(new HttpClient(service)),
            scope.ServiceProvider.GetRequiredService<ICommandsPushDeviceRepository>(),
            Options.Create(new WebPushOptions { PublicKey = publicKey, PrivateKey = privateKey, Subject = "mailto:team@example.com" }),
            Options.Create(new AppLinksOptions()),
            NullLogger<WebPushProvider>.Instance);
        provider.IsConfigured.Should().BeTrue();
        return await provider.SendAsync(RecipientId.Load(userId), new PushContent("Reminder", "school", "/tasks", "tag"), Ct);
    }

    private sealed class FakePushService(Func<string, HttpStatusCode> answer) : HttpMessageHandler
    {
        public List<(string Url, string? Authorization, string? Encoding, byte[] Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            Requests.Add((url, request.Headers.Authorization?.ToString(), request.Content!.Headers.ContentEncoding.SingleOrDefault(),
                await request.Content.ReadAsByteArrayAsync(cancellationToken)));
            return new HttpResponseMessage(answer(url)) { Content = new StringContent(string.Empty) };
        }
    }
}
