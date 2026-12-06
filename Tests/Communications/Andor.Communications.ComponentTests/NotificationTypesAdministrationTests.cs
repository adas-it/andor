using System.Net;
using System.Net.Http.Json;
using Andor.Authorizations.Domain;
using Andor.Communications.Application.Commands;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.ValueObjects;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Communications.ComponentTests;

/// <summary>
/// The back-office API for notification types: reading, editing, templates, selection rules and the
/// draft / publish workflow, through the real controllers, actors and an in-memory database.
/// </summary>
public sealed class NotificationTypesAdministrationTests(CommunicationsApiFactory factory)
    : IClassFixture<CommunicationsApiFactory>
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static string NewKey() => $"t_{Guid.NewGuid():N}"[..20];

    private async Task<(HttpClient Client, NotificationTypeOutput Type)> GivenPublishedTypeAsync(params string[] channels)
    {
        var client = factory.CreateAuthenticatedClient();
        var channelNames = channels.Length == 0 ? ["email"] : channels;
        var type = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Post, "v1/notification-types",
            new CreateNotificationTypeInput(NewKey(), "Admin type", 1, channelNames.ToList()));
        foreach (var channel in channelNames)
        {
            type = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Post, $"v1/notification-types/{type.Id}/templates",
                new NotificationTemplateInput(channel, "default", "en", "Hello", "Body of " + channel, true));
        }

        return (client, type);
    }

    private static async Task<T> SendAsync<T>(HttpClient client, HttpMethod method, string url, object? body,
        string? changedBy = null) where T : class
    {
        var (status, raw) = await SendRawAsync(client, method, url, body, changedBy);
        Assert.Equal(HttpStatusCode.OK, status);
        return System.Text.Json.JsonSerializer.Deserialize<DefaultResponse<T>>(raw, ComponentTestJson.Options)!.Data!;
    }

    private static async Task<(HttpStatusCode Status, string Raw)> SendRawAsync(HttpClient client,
        HttpMethod method, string url, object? body, string? changedBy = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: ComponentTestJson.Options);
        }

        if (changedBy is not null)
        {
            request.Headers.Add("X-Changed-By", changedBy);
        }

        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task AssertRejectedAsync(HttpClient client, HttpMethod method, string url, object? body,
        string expectedMessage)
    {
        var (status, raw) = await SendRawAsync(client, method, url, body);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains(expectedMessage, raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetById_ReturnsTheTypeWithItsTemplates_AndUnknownIdsAreRejected()
    {
        var (client, type) = await GivenPublishedTypeAsync("email", "in_app");

        var read = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Get, $"v1/notification-types/{type.Id}", null);

        Assert.Equal(type.Key, read.Key);
        Assert.Equal(2, read.Templates.Count);
        await AssertRejectedAsync(client, HttpMethod.Get, $"v1/notification-types/{Guid.NewGuid()}", null,
            "not found");
    }

    [Fact]
    public async Task Categories_ListsInformationAndMarketing()
    {
        using var client = factory.CreateAuthenticatedClient();

        var categories = await SendAsync<List<NotificationChannelOutput>>(client, HttpMethod.Get, "v1/notification-types/categories", null);

        Assert.Equal(["Information", "Marketing"], categories.Select(c => c.Name));
    }

    [Fact]
    public async Task Update_WithAnUnknownChannelName_IsRejectedAndKeepsTheType()
    {
        var (client, type) = await GivenPublishedTypeAsync();

        await AssertRejectedAsync(client, HttpMethod.Put, $"v1/notification-types/{type.Id}",
            new UpdateNotificationTypeInput("Renamed", 1, ["fax"]), "Unknown channel 'fax'");

        var read = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Get, $"v1/notification-types/{type.Id}", null);
        Assert.Equal("Admin type", read.Name);
    }

    [Fact]
    public async Task Update_OfAnUnknownType_IsRejected()
    {
        using var client = factory.CreateAuthenticatedClient();

        await AssertRejectedAsync(client, HttpMethod.Put, $"v1/notification-types/{Guid.NewGuid()}",
            new UpdateNotificationTypeInput("Renamed", 1, ["email"]), "not found");
    }

    [Fact]
    public async Task Create_WithAnInvalidKeyOrCategory_IsRejectedByTheDomain()
    {
        using var client = factory.CreateAuthenticatedClient();

        var (badKey, _) = await SendRawAsync(client, HttpMethod.Post, "v1/notification-types",
            new CreateNotificationTypeInput("Bad Key!", "Name here", 1, ["email"]));
        var (badCategory, _) = await SendRawAsync(client, HttpMethod.Post, "v1/notification-types",
            new CreateNotificationTypeInput(NewKey(), "Name here", 9, ["email"]));
        await AssertRejectedAsync(client, HttpMethod.Post, "v1/notification-types",
            new CreateNotificationTypeInput(NewKey(), "Name here", 1, ["fax"]), "Unknown channel 'fax'");

        Assert.Equal(HttpStatusCode.BadRequest, badKey);
        Assert.Equal(HttpStatusCode.BadRequest, badCategory);
    }

    [Fact]
    public async Task Templates_CanBeAddedUpdatedAndRemoved_AndUnknownOnesAreRejected()
    {
        var (client, type) = await GivenPublishedTypeAsync();
        var added = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Post, $"v1/notification-types/{type.Id}/templates",
            new NotificationTemplateInput("email", "christmas", "en", null, "Ho ho", false));
        var seasonal = added.Templates.Single(t => t.Variant == "christmas");

        var updated = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Put,
            $"v1/notification-types/{type.Id}/templates/{seasonal.Id}", new UpdateNotificationTemplateInput(null, "Ho ho ho", true));
        var removed = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Delete,
            $"v1/notification-types/{type.Id}/templates/{seasonal.Id}", null);

        Assert.Equal("Ho ho ho", updated.Templates.Single(t => t.Id == seasonal.Id).Body);
        Assert.True(updated.Templates.Single(t => t.Id == seasonal.Id).IsDefault);
        Assert.Single(removed.Templates);
        Assert.True(removed.Templates.Single().IsDefault);
        await AssertRejectedAsync(client, HttpMethod.Put,
            $"v1/notification-types/{type.Id}/templates/{Guid.NewGuid()}", new UpdateNotificationTemplateInput("s", "b", false), "not found");
        await AssertRejectedAsync(client, HttpMethod.Delete,
            $"v1/notification-types/{type.Id}/templates/{Guid.NewGuid()}", null, "not found");
        await AssertRejectedAsync(client, HttpMethod.Post, $"v1/notification-types/{type.Id}/templates",
            new NotificationTemplateInput("fax", "default", "en", "s", "b", true), "Unknown notification channel");
    }

    [Fact]
    public async Task AddingTheSameTemplateTwice_IsRejectedAsADuplicate()
    {
        var (client, type) = await GivenPublishedTypeAsync();

        await AssertRejectedAsync(client, HttpMethod.Post, $"v1/notification-types/{type.Id}/templates",
            new NotificationTemplateInput("email", "default", "en", "again", "again", false), "already exists");
    }

    [Fact]
    public async Task SelectionRules_CanBeAddedUpdatedAndRemoved_AndBadInputIsRejected()
    {
        var (client, type) = await GivenPublishedTypeAsync();
        var url = $"v1/notification-types/{type.Id}/selection-rules";

        var added = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Post, url,
            new TemplateSelectionRuleInput("Winter", "winter", null, 12, 1, 2, 28, 3, true));
        var rule = added.SelectionRules.Single();
        var updated = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Put, $"{url}/{rule.Id}",
            new TemplateSelectionRuleInput("Deep winter", "winter", "email", 12, 15, 2, 15, 4, false));
        var removed = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Delete, $"{url}/{rule.Id}", null);

        Assert.Equal("Deep winter", updated.SelectionRules.Single().Name);
        Assert.Equal("email", updated.SelectionRules.Single().Channel);
        Assert.Empty(removed.SelectionRules);
        await AssertRejectedAsync(client, HttpMethod.Post, url,
            new TemplateSelectionRuleInput("Winter", "winter", "fax", 12, 1, 2, 28, 3, true), "Unknown notification channel");
        await AssertRejectedAsync(client, HttpMethod.Put, $"{url}/{rule.Id}",
            new TemplateSelectionRuleInput("Winter", "winter", "fax", 12, 1, 2, 28, 3, true), "Unknown notification channel");
        await AssertRejectedAsync(client, HttpMethod.Post, url,
            new TemplateSelectionRuleInput("Broken", "winter", null, 2, 31, 2, 28, 3, true), "validation failed");
        await AssertRejectedAsync(client, HttpMethod.Put, $"{url}/{Guid.NewGuid()}",
            new TemplateSelectionRuleInput("Winter", "winter", null, 12, 1, 2, 28, 3, true), "not found");
        await AssertRejectedAsync(client, HttpMethod.Delete, $"{url}/{Guid.NewGuid()}", null, "not found");
    }

    [Fact]
    public async Task Draft_SavedWithTheAuthorHeader_ShowsInTheEditorUntilPublished()
    {
        var (client, type) = await GivenPublishedTypeAsync("email");
        var draft = new SaveDraftInput("Admin type v2",
        [
            new TemplateDraftEntryDto("email", "en", "default", "New subject", "Preview", "New body", true),
            new TemplateDraftEntryDto("email", "pt", "default", "Assunto", null, "Corpo", true),
        ]);

        var saved = await SendAsync<NotificationTypeEditorOutput>(client, HttpMethod.Put, $"v1/notification-types/{type.Id}/draft",
            draft, changedBy: Uri.EscapeDataString("Mei Chén"));
        var editor = await SendAsync<NotificationTypeEditorOutput>(client, HttpMethod.Get, $"v1/notification-types/{type.Id}/editor", null);
        var live = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Get, $"v1/notification-types/{type.Id}", null);

        Assert.True(saved.HasDraft);
        Assert.Equal("Mei Chén", saved.LastChangedBy);
        Assert.Equal(2, editor.Entries.Count);
        Assert.Equal("Admin type v2", editor.Name);
        Assert.Equal(1, editor.PublishedVersion);
        Assert.Equal(2, editor.NextVersion);
        Assert.Equal("Admin type", live.Name);
        Assert.Single(live.Templates);
    }

    [Fact]
    public async Task Publish_AppliesTheDraft_BumpsTheVersion_AndDiscardIsThenANoOp()
    {
        var (client, type) = await GivenPublishedTypeAsync("email");
        _ = await SendAsync<NotificationTypeEditorOutput>(client, HttpMethod.Put, $"v1/notification-types/{type.Id}/draft",
            new SaveDraftInput("Admin type", [new TemplateDraftEntryDto("email", "en", "default", "Changed", null, "Changed body", true)]));

        var published = await SendAsync<NotificationTypeEditorOutput>(client, HttpMethod.Post, $"v1/notification-types/{type.Id}/publish",
            null, changedBy: "%E0%A4%A");
        var discarded = await SendAsync<NotificationTypeEditorOutput>(client, HttpMethod.Delete, $"v1/notification-types/{type.Id}/draft", null);
        var live = await SendAsync<NotificationTypeOutput>(client, HttpMethod.Get, $"v1/notification-types/{type.Id}", null);

        Assert.Equal(2, published.PublishedVersion);
        Assert.False(published.HasDraft);
        Assert.Equal("%E0%A4%A", published.LastChangedBy);
        Assert.False(discarded.HasDraft);
        Assert.Equal("Changed body", live.Templates.Single().Body);
    }

    [Fact]
    public async Task Discard_RemovesTheDraftAndReturnsTheLiveContent()
    {
        var (client, type) = await GivenPublishedTypeAsync("email");
        _ = await SendAsync<NotificationTypeEditorOutput>(client, HttpMethod.Put, $"v1/notification-types/{type.Id}/draft",
            new SaveDraftInput("Admin type", [new TemplateDraftEntryDto("email", "en", "default", "Other", null, "Other body", true)]));

        var discarded = await SendAsync<NotificationTypeEditorOutput>(client, HttpMethod.Delete,
            $"v1/notification-types/{type.Id}/draft", null, changedBy: "Rita");

        Assert.False(discarded.HasDraft);
        Assert.Equal("Body of email", discarded.Entries.Single().Body);
        Assert.Equal("Rita", discarded.LastChangedBy);
    }

    [Fact]
    public async Task Publish_WithoutADraft_AndSavingAnInvalidDraft_AreRejected()
    {
        var (client, type) = await GivenPublishedTypeAsync("email");

        await AssertRejectedAsync(client, HttpMethod.Post, $"v1/notification-types/{type.Id}/publish",
            null, "validation failed");
        await AssertRejectedAsync(client, HttpMethod.Put, $"v1/notification-types/{type.Id}/draft",
            new SaveDraftInput("Admin type", [new TemplateDraftEntryDto("email", "en", "default", "s", null, " ", true)]), "validation failed");
        await AssertRejectedAsync(client, HttpMethod.Get, $"v1/notification-types/{Guid.NewGuid()}/editor",
            null, "not found");
    }

    [Fact]
    public async Task TestSend_RejectsBadInput_AndUnknownTypes()
    {
        var (client, type) = await GivenPublishedTypeAsync("email");
        var url = $"v1/notification-types/{type.Id}/test-send";

        await AssertRejectedAsync(client, HttpMethod.Post, url, new TestSendInput(" ", null, null, null), "valid recipient email");
        await AssertRejectedAsync(client, HttpMethod.Post, url, new TestSendInput("no-at-sign", null, null, null), "valid recipient email");
        await AssertRejectedAsync(client, HttpMethod.Post, url, new TestSendInput("a@example.com", "en", ["fax"], null), "Unknown channel 'fax'");
        await AssertRejectedAsync(client, HttpMethod.Post, url, new TestSendInput("a@example.com", "fr", null, null), "no content to test in 'fr'");
        await AssertRejectedAsync(client, HttpMethod.Post, url, new TestSendInput("a@example.com", "en", ["push"], null), "no content to test");
        await AssertRejectedAsync(client, HttpMethod.Post, $"v1/notification-types/{Guid.NewGuid()}/test-send",
            new TestSendInput("a@example.com", "en", null, null), "not found");
    }

    [Fact]
    public async Task TestSend_UsesTheDraftContentAndDefaultsTheLanguage()
    {
        var (client, type) = await GivenPublishedTypeAsync("email");
        _ = await SendAsync<NotificationTypeEditorOutput>(client, HttpMethod.Put, $"v1/notification-types/{type.Id}/draft",
            new SaveDraftInput("Admin type", [new TemplateDraftEntryDto("email", "en", "default", "Draft subject", null, "Draft body {{x}}", true)]));

        var sent = await SendAsync<TestSendOutput>(client, HttpMethod.Post, $"v1/notification-types/{type.Id}/test-send",
            new TestSendInput("tester@example.com", null, null, new Dictionary<string, string> { ["{{x}}"] = "1" }));

        Assert.Equal("pending", sent.Status);
        Assert.Equal(["email"], sent.Deliveries.Select(d => d.Channel));
    }

    [Fact]
    public async Task CreatingThroughTheService_WithTemplates_StoresThemOnTheNewType()
    {
        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<INotificationTypeCommandsService>();
        var user = new ApplicationUser(Guid.NewGuid(), "Admin", true, "TenantA");

        var result = await service.CreateAsync(new CreateNotificationTypeInput(NewKey(), "From service", 1, ["email"]),
            [new NotificationTemplateDraft(NotificationChannel.Email, "default", "en", "Subject", "Body", true)], false, user, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("Subject", result.Data!.Templates.Single().Subject);
        Assert.Equal(1, result.Data.PublishedVersion);
    }

    [Fact]
    public async Task CreatingThroughTheService_WithAnInvalidTemplate_StoresNothing()
    {
        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<INotificationTypeCommandsService>();
        var queries = scope.ServiceProvider.GetRequiredService<INotificationTypeQueriesService>();
        var user = new ApplicationUser(Guid.NewGuid(), "Admin", true, "TenantA");
        var key = NewKey();

        var result = await service.CreateAsync(new CreateNotificationTypeInput(key, "From service", 1, ["email"]),
            [new NotificationTemplateDraft(NotificationChannel.Email, "default", "en", "Subject", " ", true)], false, user, Ct);

        Assert.True(result.IsFailure);
        var list = await queries.ListAsync(Ct);
        Assert.DoesNotContain(list.Data!, t => t.Key == key);
    }

    [Fact]
    public async Task CreatingThroughTheService_WithForce_SkipsTheValidator_AndDuplicatesAreStillRefused()
    {
        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<INotificationTypeCommandsService>();
        var user = new ApplicationUser(Guid.NewGuid(), "Admin", true, "TenantA");
        var key = NewKey();
        var input = new CreateNotificationTypeInput(key, "Forced type", 1, ["email"]);

        var forced = await service.CreateAsync(input, [], true, user, Ct);
        var again = await service.CreateAsync(input, [], true, user, Ct);

        Assert.True(forced.IsSuccess);
        Assert.Contains(again.Errors, e => e.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase));
    }
}
