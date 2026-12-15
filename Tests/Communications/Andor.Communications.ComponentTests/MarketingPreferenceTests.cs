using System.Net;
using System.Net.Http.Json;
using Andor.Communications.Domain.Repositories;
using Andor.Communications.Domain.Users;
using Andor.Communications.Domain.Users.ValueObjects;
using Andor.Communications.RestApi;
using Andor.ComponentTests.Common;
using Andor.Shared.Lookups;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Communications.ComponentTests;

/// <summary>Marketing e-mails: the profile switch and the unsubscribe link of the e-mails (#285).</summary>
public sealed class MarketingPreferenceTests(CommunicationsApiFactory factory) : IClassFixture<CommunicationsApiFactory>
{
    private const string Url = "v1/preferences";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(HttpClient Client, Recipient Recipient)> SignedInUserAsync(bool optedInAtSignUp)
    {
        var userId = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var (_, recipient) = Recipient.New(RecipientId.Load(userId), "Ana", $"ana-{userId:N}@example.com",
            Language.GetByISO("en").Id, true, optedInAtSignUp, true, true);
        await scope.ServiceProvider.GetRequiredService<ICommandsRecipientRepository>().PersistAsync(recipient!, Ct);

        var client = factory.CreateClient();
        client.SetTestUser(new TestUser(userId, "User"));
        return (client, recipient!);
    }

    private static async Task<bool> MarketingOfAsync(HttpClient client)
        => (await client.GetFromJsonAsync<Andor.Foundation.Contracts.Results.DefaultResponse<MarketingPreferenceBody>>(Url, Ct))!.Data!.Marketing;

    [Fact]
    public async Task The_link_of_an_email_unsubscribes_without_signing_in_and_can_be_undone()
    {
        var (client, recipient) = await SignedInUserAsync(optedInAtSignUp: true);
        var anonymous = factory.CreateClient();

        var response = await anonymous.PostAsJsonAsync($"{Url}/unsubscribe", new UnsubscribeBody(recipient.UnsubscribeToken), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await MarketingOfAsync(client)).Should().BeFalse();

        await anonymous.PostAsJsonAsync($"{Url}/unsubscribe", new UnsubscribeBody(recipient.UnsubscribeToken, Marketing: true), Ct);
        (await MarketingOfAsync(client)).Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("nobody")]
    public async Task An_unknown_token_changes_nothing(string token)
    {
        var response = await factory.CreateClient().PostAsJsonAsync($"{Url}/unsubscribe", new UnsubscribeBody(token), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_profile_choice_wins_over_the_sign_up_consent_of_a_later_sync()
    {
        var (client, recipient) = await SignedInUserAsync(optedInAtSignUp: false);

        var response = await client.PutAsJsonAsync(Url, new MarketingPreferenceBody(true), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<ICommandsRecipientRepository>();
        var stored = (await repository.GetByIdAsync(recipient.Id, Ct))!;
        stored.Update(stored.Name, stored.Email, stored.PreferredLanguageId, true, false, true, true);
        stored.AcceptsMarketing.Should().BeTrue();
    }
}
