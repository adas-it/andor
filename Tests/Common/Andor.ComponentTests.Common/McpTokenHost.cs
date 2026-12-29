using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Andor.Authentication.Jwt;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Validation;

namespace Andor.ComponentTests.Common;

/// <summary>
/// A service with its real token validation, for tokens signed here, whose calls to other services all get a 403. It shows
/// which endpoints a token given to Claude opens (docs/docs/domains/mcp.md).
/// </summary>
public sealed class McpTokenHost<TProgram> : IDisposable where TProgram : class
{
    private const string Issuer = "https://localhost:5001/";

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly RsaSecurityKey _key;
    private readonly WebApplicationFactory<TProgram> _original = new();
    private readonly WebApplicationFactory<TProgram> _factory;
    private readonly RefusingHandler _others = new();

    public McpTokenHost()
    {
        _key = new RsaSecurityKey(_rsa) { KeyId = "mcp-test" };
        _factory = _original.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("IdentityProvider:Authority", Issuer);
            builder.ConfigureTestServices(services =>
            {
                services.Configure<OpenIddictValidationOptions>(options =>
                {
                    options.Configuration = new OpenIddictConfiguration { Issuer = new Uri(Issuer) };
                    options.Configuration.SigningKeys.Add(_key);
                });
                services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => _others));
            });
        });
    }

    /// <summary>The Authorization headers that reached other services.</summary>
    public IReadOnlyCollection<string?> Forwarded => _others.Tokens;

    /// <summary>What a token given to Claude opens: "Controller.Action", with " (changes)" where it also needs that scope.</summary>
    public IEnumerable<string> Opened()
        => _factory.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints)
            .Where(e => e.Metadata.GetMetadata<AllowMcpTokenAttribute>() is not null)
            .Select(e => (Action: e.Metadata.GetRequiredMetadata<ControllerActionDescriptor>(),
                e.Metadata.GetRequiredMetadata<AllowMcpTokenAttribute>().Changes))
            .Select(e => $"{e.Action.ControllerName}.{e.Action.MethodInfo.Name}{(e.Changes ? " (changes)" : string.Empty)}")
            .Distinct();

    public async Task<HttpStatusCode> SendAsync(HttpMethod method, string path, params string[] scopes)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(method, path) { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", Token(scopes)) } };
        if (method != HttpMethod.Get)
        {
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    public void Dispose()
    {
        _factory.Dispose();
        _original.Dispose();
        _others.Dispose();
        _rsa.Dispose();
    }

    private string Token(string[] scopes) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = Issuer,
        TokenType = "at+jwt",
        Expires = DateTime.UtcNow.AddMinutes(5),
        SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        Claims = new Dictionary<string, object>
        {
            ["sub"] = Guid.NewGuid().ToString(),
            ["aud"] = McpTokens.Audience,
            ["scope"] = string.Join(' ', scopes),
        },
    });

    private sealed class RefusingHandler : HttpMessageHandler
    {
        public System.Collections.Concurrent.ConcurrentQueue<string?> Tokens { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Tokens.Enqueue(request.Headers.Authorization?.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden) { RequestMessage = request });
        }
    }
}
