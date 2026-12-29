using System.Net;
using System.Net.Http.Json;
using Andor.Chat.Application;
using Andor.Chat.Contracts;
using Andor.ComponentTests.Common;

namespace Andor.Chat.ComponentTests;

public class Phase6SubjectChatTests(ChatApiFactory factory) : IClassFixture<ChatApiFactory>
{
    [Fact]
    public async Task AssetSubjectTopic_GetReturnsNullBeforeFirstMessage_ThenCreatesInOneWriteAndAppearsInTopics()
    {
        var accountId = Guid.NewGuid();
        var owner = new TestUser(Guid.NewGuid(), "Users");
        var viewer = new TestUser(Guid.NewGuid(), "Users");
        factory.Accounts.Member(accountId, owner, "Ana", canView: true, canWrite: true);
        factory.Accounts.Member(accountId, viewer, "Bruno", canView: true, canWrite: true);
        var assetId = factory.Accounts.Asset(accountId, "Apartamento", "#1976D2", 2, "house");

        var client = factory.CreateAuthenticatedClient(owner);
        var viewerClient = factory.CreateAuthenticatedClient(viewer);

        // Before any message: GET returns data: null
        var before = await client.GetAsync($"v1/account/{accountId}/subjects/asset/{assetId}");
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        var beforeBody = await before.Content.ReadAsStringAsync();
        Assert.Contains("\"data\":null", beforeBody);

        // First message creates topic + message in one write
        var posted = await (await client.PostAsJsonAsync(
            $"v1/account/{accountId}/subjects/asset/{assetId}/messages",
            new PostMessageInput("Vamos pintar a sala?"))).DataAsync<ChatMessageOutput>();
        Assert.NotNull(posted.TopicId);
        Assert.Equal("Vamos pintar a sala?", posted.Text);

        // GET subject now returns the topic with subject metadata and 1 message
        var topic = await (await client.GetAsync($"v1/account/{accountId}/subjects/asset/{assetId}"))
            .DataAsync<ChatTopicOutput>();
        Assert.Equal(posted.TopicId, topic.Id);
        Assert.Null(topic.MovementId);
        Assert.NotNull(topic.Subject);
        Assert.Equal("asset", topic.Subject!.Type);
        Assert.Equal("Apartamento", topic.Subject.Name);
        Assert.Equal("house", topic.Subject.TemplateKey);
        Assert.Equal(2, topic.Subject.CoverScene);
        Assert.False(topic.Subject.Deleted);
        Assert.Single(topic.Messages);

        // Viewer can also reply (spec: Owner, Editor, and Viewer write in chat)
        var reply = await (await viewerClient.PostAsJsonAsync(
            $"v1/account/{accountId}/subjects/asset/{assetId}/messages",
            new PostMessageInput("Sim, no próximo mês!"))).DataAsync<ChatMessageOutput>();
        Assert.Equal(topic.Id, reply.TopicId);

        // Appears in topics list with subject metadata
        var topics = await (await client.GetAsync($"v1/account/{accountId}/topics"))
            .DataAsync<List<ChatTopicListItemOutput>>();
        var listed = Assert.Single(topics, t => t.Id == topic.Id);
        Assert.NotNull(listed.Subject);
        Assert.Equal("Apartamento", listed.Subject!.Name);
        Assert.Equal(1, listed.ReplyCount);
    }

    [Fact]
    public async Task ProjectSubjectTopic_ResolveReopenOnWrite_DismissArchive_AndDeletedSubjectReturns17013()
    {
        var accountId = Guid.NewGuid();
        var owner = new TestUser(Guid.NewGuid(), "Users");
        var stranger = new TestUser(Guid.NewGuid(), "Users");
        factory.Accounts.Member(accountId, owner, "Clara", canView: true, canWrite: true);
        var projectId = factory.Accounts.Project(accountId, "Viagem Japão", "#2E7D32", 1, "trip");

        var client = factory.CreateAuthenticatedClient(owner);
        var strangerClient = factory.CreateAuthenticatedClient(stranger);

        // Stranger gets 403
        var strangerResp = await strangerClient.GetAsync($"v1/account/{accountId}/subjects/project/{projectId}");
        Assert.Equal(HttpStatusCode.Forbidden, strangerResp.StatusCode);

        // Post opening message on project
        var msg1 = await (await client.PostAsJsonAsync(
            $"v1/account/{accountId}/subjects/project/{projectId}/messages",
            new PostMessageInput("Comprar passagens em outubro"))).DataAsync<ChatMessageOutput>();
        var topicId = msg1.TopicId!;

        // Resolve ("Archive"), then write again -> reopens automatically
        var resolved = await (await client.PostAsync($"v1/account/{accountId}/topics/{topicId}/resolve", null))
            .DataAsync<ChatTopicRefOutput>();
        Assert.Equal("resolved", resolved.Status);

        var msg2 = await (await client.PostAsJsonAsync(
            $"v1/account/{accountId}/subjects/project/{projectId}/messages",
            new PostMessageInput("Achei promoção!"))).DataAsync<ChatMessageOutput>();
        Assert.Equal(topicId, msg2.TopicId);

        var reopenedTopic = await (await client.GetAsync($"v1/account/{accountId}/topics/{topicId}"))
            .DataAsync<ChatTopicOutput>();
        Assert.Equal("open", reopenedTopic.Status);

        // Dismiss archive offer
        var dismissResp = await client.PostAsync($"v1/account/{accountId}/topics/{topicId}/dismiss-archive", null);
        Assert.Equal(HttpStatusCode.OK, dismissResp.StatusCode);
        var afterDismiss = await (await client.GetAsync($"v1/account/{accountId}/topics/{topicId}"))
            .DataAsync<ChatTopicOutput>();
        Assert.NotNull(afterDismiss.ArchiveOfferDismissedAt);

        // Delete the project -> reading works (with deleted: true), writing returns 17013
        factory.Accounts.Projects[accountId][projectId] = new ChatSubjectOutput("project", projectId.ToString(), "Viagem Japão", "#2E7D32", 1, "trip", true);

        var readDeleted = await (await client.GetAsync($"v1/account/{accountId}/subjects/project/{projectId}"))
            .DataAsync<ChatTopicOutput>();
        Assert.True(readDeleted.Subject!.Deleted);

        var writeDeleted = await client.PostAsJsonAsync(
            $"v1/account/{accountId}/subjects/project/{projectId}/messages",
            new PostMessageInput("Ainda dá pra escrever?"));
        var errCode = await writeDeleted.ErrorAsync();
        Assert.Equal(ChatErrors.SubjectDeleted, errCode);

        var replyDeleted = await client.PostAsJsonAsync(
            $"v1/account/{accountId}/topics/{topicId}/messages",
            new PostMessageInput("Resposta no tópico apagado"));
        Assert.Equal(ChatErrors.SubjectDeleted, await replyDeleted.ErrorAsync());
    }
}
