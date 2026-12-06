using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Andor.ComponentTests.Common;
using Andor.Identity.Contracts;
using System.Text.RegularExpressions;
using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Identity.Tests;

/// <summary>A browser against the hosted service: keeps cookies and sends the antiforgery token scraped from the form page.</summary>
public sealed partial class BrowserSession(HttpClient client)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public HttpClient Client { get; } = client;

    public Task<HttpResponseMessage> GetAsync(string url) => Client.GetAsync(url, Ct);

    /// <summary>Opens <paramref name="formPage"/> to obtain the antiforgery pair, then posts the form to <paramref name="postUrl"/>.</summary>
    public async Task<HttpResponseMessage> PostFormAsync(string formPage, string postUrl, params (string Name, string Value)[] fields)
    {
        var page = await Client.GetAsync(formPage, Ct);
        page.StatusCode.Should().Be(HttpStatusCode.OK, "the form page {0} must render before it is posted", formPage);
        var token = TokenPattern().Match(await page.Content.ReadAsStringAsync(Ct)).Groups[1].Value;
        token.Should().NotBeNullOrEmpty();

        var form = fields.Select(field => KeyValuePair.Create(field.Name, field.Value)).Append(KeyValuePair.Create("__RequestVerificationToken", WebUtility.HtmlDecode(token)));
        return await Client.PostAsync(postUrl, new FormUrlEncodedContent(form), Ct);
    }

    public static async Task<string> BodyAsync(HttpResponseMessage response) => await response.Content.ReadAsStringAsync(Ct);

    [GeneratedRegex("name=\"__RequestVerificationToken\" value=\"([^\"]+)\"")]
    private static partial Regex TokenPattern();
}

public static class IdentityHostExtensions
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<DefaultResponse<T>> ReadEnvelopeAsync<T>(this HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<DefaultResponse<T>>(Json, TestContext.Current.CancellationToken))!;

    public static DefaultResponse<T> ParseEnvelope<T>(string json) => JsonSerializer.Deserialize<DefaultResponse<T>>(json, Json)!;

    public static async Task<string[]> ErrorCodesAsync(this HttpResponseMessage response)
        => (await response.ReadEnvelopeAsync<object>()).Errors.Select(error => error.Code).ToArray();

    public static HttpClient AdminAs(this IdentityApiFactory factory, ApplicationUser admin)
        => factory.CreateAdminClient(new TestUser(admin.Id, IdentityGroups.Admin));

    public static Task<HttpResponseMessage> PostJsonAsync<T>(this HttpClient client, string url, T body)
        => client.PostAsJsonAsync(url, body, Json, TestContext.Current.CancellationToken);

    public static Task<HttpResponseMessage> PutJsonAsync<T>(this HttpClient client, string url, T body)
        => client.PutAsJsonAsync(url, body, Json, TestContext.Current.CancellationToken);

    /// <summary>Runs <paramref name="action"/> in a scope of the hosted service, against its database.</summary>
    public static async Task<T> InScopeAsync<T>(this IdentityApiFactory factory, Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    public static Task<ApplicationUser> CreateUserAsync(
        this IdentityApiFactory factory, string userName, string group = IdentityGroups.Users, bool mustChangePassword = false,
        string password = AccountFixture.StrongPassword)
        => factory.InScopeAsync(async services =>
        {
            var (result, user) = await services.GetRequiredService<AccountService>().CreateUserAsync(
                userName, userName, $"{userName}@example.test", null, group, password, true, mustChangePassword,
                TestContext.Current.CancellationToken);
            result.Succeeded.Should().BeTrue(string.Join(",", result.Errors));
            return user!;
        });

    public static Task<ApplicationUser> ReloadUserAsync(this IdentityApiFactory factory, string userName)
        => factory.InScopeAsync(async services => await services.GetRequiredService<AppDbContext>().Users
            .AsNoTracking().Include(user => user.Memberships)
            .SingleAsync(user => user.UserName == userName, TestContext.Current.CancellationToken));
}
