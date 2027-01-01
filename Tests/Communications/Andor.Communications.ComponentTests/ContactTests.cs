using System.Net;
using System.Net.Http.Json;
using Andor.Communications.Application.Channels;
using Andor.Communications.Application.Interfaces;
using Andor.Communications.Application.Notifications;
using Andor.Communications.Contracts.Requests;
using Andor.Communications.Contracts.Responses;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.ComponentTests.Common;
using Andor.Foundation.Contracts.Results;
using Andor.Shared.Lookups;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Communications.ComponentTests;

/// <summary>"Contact us": POST v1/communications/contact ends up as one e-mail in the team's inbox.</summary>
public sealed class ContactTests(CommunicationsApiFactory factory) : IClassFixture<CommunicationsApiFactory>
{
    private const string Url = "v1/communications/contact";
    private const string Inbox = CommunicationsApiFactory.ContactInbox;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(HttpClient Client, Guid UserId)> SignedInUserAsync()
    {
        var userId = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var (_, recipient) = Recipient.New(RecipientId.Load(userId), "Ana", $"ana-{userId:N}@example.com",
            Language.GetByISO("en").Id, true, false, true, true);
        await scope.ServiceProvider.GetRequiredService<ICommandsRecipientRepository>().PersistAsync(recipient!, Ct);

        var client = factory.CreateClient();
        client.SetTestUser(new TestUser(userId, "User"));
        return (client, userId);
    }

    [Fact]
    public async Task A_message_reaches_the_team_with_what_was_typed_encoded()
    {
        var (client, userId) = await SignedInUserAsync();
        await CreateContactTypeAsync(client);

        var response = await client.PostAsJsonAsync(Url,
            new ContactInput("Help\r\nme", "Line one\n<script>alert(1)</script>"), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<DefaultResponse<NotificationAcceptedOutput>>(ComponentTestJson.Options, Ct);
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<INotificationDispatcher>().DispatchAsync(body!.Data!.NotificationId, Ct);

        var mail = factory.Smtp.SentTo(Inbox).Should().ContainSingle().Subject;
        mail.Subject.Should().Be("[Lemven] Help me");
        mail.Body.Should().Be($"Ana|ana-{userId:N}@example.com|Line one<br>&lt;script&gt;alert(1)&lt;/script&gt;");
    }

    [Theory]
    [InlineData("", "text")]
    [InlineData("subject", "  ")]
    [InlineData(null, null)]
    public async Task An_incomplete_message_is_refused(string? subject, string? message)
    {
        var (client, _) = await SignedInUserAsync();

        var response = await client.PostAsJsonAsync(Url, new ContactInput(subject, message), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task One_person_can_only_write_a_few_times_an_hour()
    {
        var (client, _) = await SignedInUserAsync();
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i <= Andor.Communications.RestApi.ContactRateLimits.PermitLimit; i++)
        {
            statuses.Add((await client.PostAsJsonAsync(Url, new ContactInput("", ""), Ct)).StatusCode);
        }

        statuses[^1].Should().Be(HttpStatusCode.TooManyRequests);
        statuses[..^1].Should().NotContain(HttpStatusCode.TooManyRequests);
    }

    private static async Task CreateContactTypeAsync(HttpClient client)
    {
        var created = await client.PostAsJsonAsync("v1/notification-types",
            new CreateNotificationTypeInput(ContactService.NotificationTypeKey, "Contact us", 1, ["email"]),
            ComponentTestJson.Options, Ct);
        var type = (await created.Content.ReadFromJsonAsync<DefaultResponse<NotificationTypeOutput>>(ComponentTestJson.Options, Ct))!.Data!;
        await client.PostAsJsonAsync($"v1/notification-types/{type.Id}/templates",
            new NotificationTemplateInput("email", "default", Language.Portuguese.ISO, "[Lemven] <subject_text>",
                "<name>|<email>|<message>", true), ComponentTestJson.Options, Ct);
    }
}
