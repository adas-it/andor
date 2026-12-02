using System.Net;
using System.Net.Http.Json;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.Infrastructure.Context;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Shared.Lookups;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Communications.ComponentTests;

/// <summary>
/// Component tests for POST /v1/notifications and the notification-type administration API: multi-channel
/// fan-out, seasonal template selection, idempotency, per-channel retries and the legacy welcome path.
/// Deliveries run inline (<c>Notifications:DispatchMode=InProcess</c>) with SMTP faked by <see cref="FakeSmtp"/>.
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

        var accepted = await RequestAsync(client, new RequestNotificationInput(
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
        var accepted = await RequestAsync(client, new RequestNotificationInput(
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

        var accepted = await RequestAsync(client, new RequestNotificationInput(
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

        var accepted = await RequestAsync(client, new RequestNotificationInput(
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

        var accepted = await RequestAsync(client, new RequestNotificationInput(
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

        var first = await RequestAsync(client, input, key);
        var second = await RequestAsync(client, input, key);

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

        var accepted = await RequestAsync(client, new RequestNotificationInput(
            Type: type.Key, RecipientEmail: email, RecipientId: recipientId, ContentLanguage: "en"));

        accepted.Status.Should().Be("partially_sent");
        accepted.Deliveries.Should().Contain(d => d.Channel == "email" && d.Status == "failed");
        accepted.Deliveries.Should().Contain(d => d.Channel == "in_app" && d.Status == "sent");

        _factory.Smtp.FailFor.Remove(email);
        var retried = await PostOkAsync<NotificationOutput>(client, $"v1/notifications/{accepted.NotificationId}/retry", null);

        retried.Status.Should().Be("sent");
        retried.Deliveries.Single(d => d.Channel == "email").Attempts.Should().Be(2);
        retried.Deliveries.Single(d => d.Channel == "in_app").Attempts.Should().Be(1);

        // Retrying a fully delivered notification is a no-op for every channel.
        await client.PostAsync($"v1/notifications/{accepted.NotificationId}/retry", null);

        _factory.Smtp.SentTo(email).Should().ContainSingle();
        (await InboxAsync(recipientId)).Should().ContainSingle();

        var history = await GetOkAsync<NotificationListOutput>(client, $"v1/notifications?recipient={email}");
        history.Items.Should().ContainSingle(n => n.Id == accepted.NotificationId && n.Status == "sent");
    }

    [Fact]
    public async Task LegacyWelcomeRequest_FromTheQueue_ResolvesTheDefaultTemplate_AndQueueRedeliveryIsIdempotent()
    {
        using var client = _factory.CreateAuthenticatedClient();

        // Same shape as the seeded welcome rule: an in-house (email) template titled "wellcome".
        var ruleResponse = await client.PostAsJsonAsync("v1/Communications/rules",
            new CreateRuleInput("Welcome legacy", 1, [new RuleTemplateInput("Welcome <name>", "en", "wellcome", 1)], false),
            ComponentTestJson.Options);
        var rule = (await ruleResponse.Content.ReadFromJsonAsync<DefaultResponse<RuleOutput>>(ComponentTestJson.Options))!.Data!;

        var userId = Guid.NewGuid();
        var email = NewEmail();
        using (var scope = _factory.Services.CreateScope())
        {
            var (_, recipient) = Recipient.New(RecipientId.Load(userId), "Ana", email,
                Language.GetByISO("en").Id, true, false, true, true);
            await scope.ServiceProvider.GetRequiredService<ICommandsRecipientRepository>()
                .PersistAsync(recipient!, CancellationToken.None);
        }

        var input = new RequestCommunicationInput(rule.Id, "wellcome", userId, null, null, null);
        for (var delivery = 0; delivery < 2; delivery++)
        {
            using var scope = _factory.Services.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<IRequestCommunicationService>()
                .RequestAsync(input, "request-communication:message-1-" + userId, CancellationToken.None);
            result.IsSuccess.Should().BeTrue();
        }

        _factory.Smtp.SentTo(email).Should().ContainSingle(m => m.Body == "Welcome Ana" && m.Subject == "wellcome");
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
            new CreateNotificationTypeInput(type.Key, "Again", 1, ["email"]), ComponentTestJson.Options);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Request_WithoutAuthentication_ReturnsUnauthorized()
    {
        using var client = _factory.CreateClient();
        client.SetAnonymous();

        var response = await client.PostAsJsonAsync("v1/notifications",
            new RequestNotificationInput(Type: "welcome", RecipientEmail: NewEmail(), ContentLanguage: "en"),
            ComponentTestJson.Options);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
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

    private static async Task<NotificationAcceptedOutput> RequestAsync(HttpClient client, RequestNotificationInput input,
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

        return await ReadOkAsync<NotificationAcceptedOutput>(await client.SendAsync(request));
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
