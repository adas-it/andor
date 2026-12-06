using System.Net;
using System.Net.Http.Json;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Application.Notifications;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Infrastructure.Context;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Infrastructure.Outbox;
using Andor.Shared.Lookups;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Communications.ComponentTests;

/// <summary>
/// Component tests for POST /v1/notifications and the notification-type administration API: multi-channel
/// fan-out, seasonal template selection, idempotency, per-channel retries and queue redelivery.
/// The queue side is played by running the dispatcher, with SMTP faked by <see cref="FakeSmtp"/>.
/// </summary>
public sealed class NotificationsControllerTests : IClassFixture<CommunicationsApiFactory>
{
    private readonly CommunicationsApiFactory _factory;

    public NotificationsControllerTests(CommunicationsApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Request_FansOutToEmailAndInApp_WithOneTemplatePerChannel()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "email", "in_app");
        var recipientId = Guid.NewGuid();
        var email = NewEmail();

        var accepted = await RequestAndDeliverAsync(client, new RequestNotificationInput(
            Type: type.Key, RecipientEmail: email, RecipientId: recipientId, ContentLanguage: "en",
            Values: new() { ["{{name}}"] = "Ana" }, IdempotencyKey: Guid.NewGuid().ToString()));

        accepted.Status.Should().Be("sent");
        accepted.Deliveries.Should().HaveCount(2).And.OnlyContain(d => d.Status == "sent");
        _factory.Smtp.SentTo(email).Should().ContainSingle(m => m.Body == "Hello Ana by email");
        (await InboxAsync(recipientId)).Should().ContainSingle(m => m.Body == "Hello Ana in the app");
    }

    [Fact]
    public async Task Request_ByEmailOfARegisteredUser_AlsoReachesTheirInbox_InTheirLanguage()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "email", "in_app");
        var userId = Guid.NewGuid();
        var email = NewEmail();
        using (var scope = _factory.Services.CreateScope())
        {
            var (_, recipient) = Recipient.New(RecipientId.Load(userId), "Ana", email,
                Language.GetByISO("en").Id, true, false, true, true);
            await scope.ServiceProvider.GetRequiredService<ICommandsRecipientRepository>()
                .PersistAsync(recipient!, CancellationToken.None);
        }

        // Outbox events carry UserId = Guid.Empty when the request names only an address (account invites).
        var accepted = await RequestAndDeliverAsync(client, new RequestNotificationInput(
            Type: type.Key, UserId: Guid.Empty, RecipientEmail: email,
            Values: new() { ["{{name}}"] = "Ana" }));

        accepted.Deliveries.Should().HaveCount(2).And.OnlyContain(d => d.Status == "sent");
        (await InboxAsync(userId)).Should().ContainSingle(m => m.Body == "Hello Ana in the app");
    }

    [Fact]
    public async Task Request_ByEmailOutsideThePlatform_SendsTheEmailOnly()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "email", "in_app");
        var email = NewEmail();

        var accepted = await RequestAndDeliverAsync(client, new RequestNotificationInput(
            Type: type.Key, RecipientEmail: email, ContentLanguage: "en", Values: new() { ["{{name}}"] = "Bia" }));

        accepted.Status.Should().Be("sent");
        accepted.Deliveries.Should().ContainSingle(d => d.Channel == "email" && d.Status == "sent");
        _factory.Smtp.SentTo(email).Should().ContainSingle(m => m.Body == "Hello Bia by email");
    }

    [Fact]
    public async Task Request_RestrictedToOneChannel_OnlyDeliversThatChannel()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "email", "in_app");
        var recipientId = Guid.NewGuid();
        var email = NewEmail();

        var accepted = await RequestAndDeliverAsync(client, new RequestNotificationInput(
            Type: type.Key, RecipientEmail: email, RecipientId: recipientId, ContentLanguage: "en",
            Channels: ["in_app"]));

        accepted.Deliveries.Should().ContainSingle(d => d.Channel == "in_app" && d.Status == "sent");
        _factory.Smtp.SentTo(email).Should().BeEmpty();
    }

    [Fact]
    public async Task Request_ActiveSelectionRule_PicksTheSeasonalVariant()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "email");
        await PostOkAsync<NotificationTypeOutput>(client, $"v1/notification-types/{type.Id}/templates",
            new NotificationTemplateInput("email", "halloween", "en", "Boo", "Spooky hello {{name}}", false));
        var withRule = await PostOkAsync<NotificationTypeOutput>(client, $"v1/notification-types/{type.Id}/selection-rules",
            new TemplateSelectionRuleInput("All year", "halloween", "email", 1, 1, 12, 31, 10, true));
        var email = NewEmail();

        var accepted = await RequestAndDeliverAsync(client, new RequestNotificationInput(
            Type: type.Key, RecipientEmail: email, ContentLanguage: "en", Values: new() { ["{{name}}"] = "Ana" }));

        withRule.SelectionRules.Should().ContainSingle(r => r.ActiveNow);
        accepted.Deliveries.Should().ContainSingle(d => d.Variant == "halloween");
        _factory.Smtp.SentTo(email).Should().ContainSingle(m => m.Body == "Spooky hello Ana" && m.Subject == "Boo");
    }

    [Fact]
    public async Task Request_WithSameIdempotencyKey_DoesNotDeliverTwice()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "email");
        var email = NewEmail();
        var input = new RequestNotificationInput(Type: type.Key, RecipientEmail: email, ContentLanguage: "en");
        var key = Guid.NewGuid().ToString();

        var first = await RequestAndDeliverAsync(client, input, key);
        var second = await RequestAndDeliverAsync(client, input, key);

        second.Duplicate.Should().BeTrue();
        second.NotificationId.Should().Be(first.NotificationId);
        _factory.Smtp.SentTo(email).Should().ContainSingle();
    }

    [Fact]
    public async Task Retry_AfterEmailFailure_ResendsEmailOnly_AndNeverDuplicatesTheInAppDelivery()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "email", "in_app");
        var recipientId = Guid.NewGuid();
        var email = NewEmail();
        _factory.Smtp.FailFor.Add(email);

        var accepted = await RequestAndDeliverAsync(client, new RequestNotificationInput(
            Type: type.Key, RecipientEmail: email, RecipientId: recipientId, ContentLanguage: "en"));

        accepted.Status.Should().Be("partially_sent");
        accepted.Deliveries.Should().Contain(d => d.Channel == "email" && d.Status == "failed");
        accepted.Deliveries.Should().Contain(d => d.Channel == "in_app" && d.Status == "sent");

        _factory.Smtp.FailFor.Remove(email);
        await PostOkAsync<NotificationOutput>(client, $"v1/notifications/{accepted.NotificationId}/retry", null);
        var retried = await DeliverAsync(accepted.NotificationId);

        retried.Status.Should().Be("sent");
        retried.Deliveries.Single(d => d.Channel == "email").Attempts.Should().Be(2);
        retried.Deliveries.Single(d => d.Channel == "in_app").Attempts.Should().Be(1);

        // Retrying a fully delivered notification is a no-op for every channel.
        await client.PostAsync($"v1/notifications/{accepted.NotificationId}/retry", null, TestContext.Current.CancellationToken);

        _factory.Smtp.SentTo(email).Should().ContainSingle();
        (await InboxAsync(recipientId)).Should().ContainSingle();

        var history = await GetOkAsync<NotificationListOutput>(client, $"v1/notifications?recipient={email}");
        history.Items.Should().ContainSingle(n => n.Id == accepted.NotificationId && n.Status == "sent");
    }

    [Fact]
    public async Task RequestForAUser_FromTheQueue_EnrichesFromTheRecipient_AndRedeliveryIsIdempotent()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "email");

        var userId = Guid.NewGuid();
        var email = NewEmail();
        using (var scope = _factory.Services.CreateScope())
        {
            var (_, recipient) = Recipient.New(RecipientId.Load(userId), "Ana", email,
                Language.GetByISO("en").Id, true, false, true, true);
            await scope.ServiceProvider.GetRequiredService<ICommandsRecipientRepository>()
                .PersistAsync(recipient!, CancellationToken.None);
        }

        var input = new RequestNotificationInput(Type: type.Key, UserId: userId,
            IdempotencyKey: "request-notification:" + userId);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var scope = _factory.Services.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<INotificationRequestService>()
                .RequestAsync(input, Guid.Empty, CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
            await DeliverAsync(result.Data!.NotificationId);
        }

        _factory.Smtp.SentTo(email).Should().ContainSingle(m => m.Subject == "Welcome");
    }

    [Fact]
    public async Task NotificationTypes_CanBeListedAndUpdated_AndExposeTheirChannels()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "email");

        var channels = await GetOkAsync<List<NotificationChannelOutput>>(client, "v1/notification-types/channels");
        var updated = await SendOkAsync<NotificationTypeOutput>(client, HttpMethod.Put, $"v1/notification-types/{type.Id}",
            new UpdateNotificationTypeInput("Renamed", 1, ["email", "push"]));
        var list = await GetOkAsync<List<NotificationTypeSummaryOutput>>(client, "v1/notification-types");

        channels.Select(c => c.Name).Should().Equal("email", "push", "in_app");
        updated.Name.Should().Be("Renamed");
        updated.Channels.Should().Equal("email", "push");
        list.Should().Contain(t => t.Id == type.Id && t.TemplateCount == 1);
    }

    [Fact]
    public async Task CreatingADuplicateKey_IsRejected()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "email");

        var response = await client.PostAsJsonAsync("v1/notification-types",
            new CreateNotificationTypeInput(type.Key, "Again", 1, ["email"]), ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Request_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();
        client.SetAnonymous();

        var response = await client.PostAsJsonAsync("v1/notifications",
            new RequestNotificationInput(Type: "welcome", RecipientEmail: NewEmail(), ContentLanguage: "en"),
            ComponentTestJson.Options, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task TestSend_GoesThroughTheOutbox_AndIsDeliveredByTheQueueSide()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "email");
        var email = NewEmail();

        var result = await PostOkAsync<TestSendOutput>(client, $"v1/notification-types/{type.Id}/test-send",
            new TestSendInput(email, "en", null, null));

        result.Status.Should().Be("pending");
        _factory.Smtp.SentTo(email).Should().BeEmpty("the API only publishes");
        var notificationId = result.NotificationId.ToString();
        using (var scope = _factory.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<CommunicationContext>();
            (await context.Set<OutboxMessage>().AsNoTracking().CountAsync(m => m.Content.Contains(notificationId), TestContext.Current.CancellationToken))
                .Should().Be(1);
        }

        await DeliverAsync(result.NotificationId);

        _factory.Smtp.SentTo(email).Should().ContainSingle(m => m.Subject.StartsWith(NotificationTestSendService.SubjectPrefix));
    }

    [Fact]
    public async Task Inbox_ReturnsTheCallersInAppMessages()
    {
        using var client = _factory.CreateAuthenticatedClient();
        var type = await CreateTypeAsync(client, "in_app");
        var recipientId = Guid.NewGuid();
        await RequestAndDeliverAsync(client, new RequestNotificationInput(
            Type: type.Key, RecipientId: recipientId, ContentLanguage: "en", Values: new() { ["{{name}}"] = "Ana" }));
        using var recipient = _factory.CreateAuthenticatedClient(TestUser.Default with { Id = recipientId });

        var inbox = await GetOkAsync<List<MessageOutput>>(recipient, "v1/communications/messages");

        inbox.Should().ContainSingle(m => m.Body == "Hello Ana in the app");
    }

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private static async Task<NotificationTypeOutput> CreateTypeAsync(HttpClient client, params string[] channels)
    {
        var key = $"t_{Guid.NewGuid():N}"[..20];
        var type = await PostOkAsync<NotificationTypeOutput>(client, "v1/notification-types",
            new CreateNotificationTypeInput(key, "Test type", 1, channels.ToList()));

        foreach (var channel in channels)
        {
            var body = channel == "email" ? "Hello {{name}} by email" : "Hello {{name}} in the app";
            type = await PostOkAsync<NotificationTypeOutput>(client, $"v1/notification-types/{type.Id}/templates",
                new NotificationTemplateInput(channel, "default", "en", "Welcome", body, true));
        }

        return type;
    }

    private async Task<List<Andor.Communications.Domain.Messages.Message>> InboxAsync(Guid recipientId)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CommunicationContext>();
        var id = RecipientId.Load(recipientId);
        return await context.Message.AsNoTracking().Where(m => m.RecipientId == id).ToListAsync();
    }

    private async Task<NotificationOutput> DeliverAsync(Guid notificationId)
    {
        using var scope = _factory.Services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<INotificationDispatcher>()
            .DispatchAsync(notificationId, CancellationToken.None);
        return result.Data!;
    }

    private async Task<NotificationAcceptedOutput> RequestAndDeliverAsync(HttpClient client, RequestNotificationInput input,
        string? idempotencyHeader = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/notifications")
        {
            Content = JsonContent.Create(input, options: ComponentTestJson.Options),
        };
        if (idempotencyHeader is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyHeader);
        }

        var accepted = await ReadOkAsync<NotificationAcceptedOutput>(await client.SendAsync(request));
        var delivered = await DeliverAsync(accepted.NotificationId);
        return accepted with { Status = delivered.Status, Deliveries = delivered.Deliveries };
    }

    private static Task<T> PostOkAsync<T>(HttpClient client, string url, object? body) where T : class
        => SendOkAsync<T>(client, HttpMethod.Post, url, body);

    private static async Task<T> SendOkAsync<T>(HttpClient client, HttpMethod method, string url, object? body) where T : class
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: ComponentTestJson.Options);
        }

        return await ReadOkAsync<T>(await client.SendAsync(request));
    }

    private static async Task<T> GetOkAsync<T>(HttpClient client, string url) where T : class
        => await ReadOkAsync<T>(await client.GetAsync(url));

    private static async Task<T> ReadOkAsync<T>(HttpResponseMessage response) where T : class
    {
        var raw = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, raw);
        var body = System.Text.Json.JsonSerializer.Deserialize<DefaultResponse<T>>(raw, ComponentTestJson.Options);
        return body!.Data!;
    }
}
