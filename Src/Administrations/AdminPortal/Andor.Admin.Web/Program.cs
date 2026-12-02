using Andor.Admin.SharedUi;
using Andor.Admin.Web.Authentication;
using Andor.Admin.Web.Components;
using Andor.Admin.Web.Localization;
using Andor.Admin.Web.Shell;
using Andor.ServiceDefaults;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.IdentityModel.Tokens;
using System.Net.Http.Headers;
using Andor.ConfigVault.Client;

var builder = WebApplication.CreateBuilder(args);

// Secrets (connection strings, Service Bus keys, client secrets) come from ConfigVault. Must run before
// anything reads configuration. Bootstrap settings: ConfigVault:Url + ConfigVault:Token (supplied by Aspire).
await builder.Configuration.AddConfigVaultAsync();

builder.AddServiceDefaults();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddSharedUi();
builder.Services.AddShell(builder.Configuration);
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddLocalization();
builder.Services.AddScoped<WebText>();

// Back-office access to the Communications API (templates, drafts, test sends). The browser never calls it
// directly: /api/communications/* below forwards with the signed-in admin's access token. The call goes
// through the gateway (YARP "reverse-proxy"), whose /communications route strips the prefix, so it is
// resolved by Aspire service discovery locally; set Communications:BaseAddress to the gateway URL plus
// "/communications" elsewhere.
builder.Services.AddHttpClient("CommunicationsApi", client =>
{
    var baseAddress = builder.Configuration["Communications:BaseAddress"] ?? "https+http://reverse-proxy/communications";
    client.BaseAddress = new Uri($"{baseAddress.TrimEnd('/')}/");
});

// Plans (Subscriptions API) and the per-budget role matrix (Accounts API), both through the gateway like Communications.
// Set Subscriptions:BaseAddress / Accounts:BaseAddress to the gateway URL plus the route prefix elsewhere.
builder.Services.AddHttpClient("SubscriptionsApi", client =>
{
    var baseAddress = builder.Configuration["Subscriptions:BaseAddress"] ?? "https+http://reverse-proxy/subscriptions";
    client.BaseAddress = new Uri($"{baseAddress.TrimEnd('/')}/");
});
builder.Services.AddHttpClient("AccountsApi", client =>
{
    var baseAddress = builder.Configuration["Accounts:BaseAddress"] ?? "https+http://reverse-proxy/accounts";
    client.BaseAddress = new Uri($"{baseAddress.TrimEnd('/')}/");
});

// ConfigVault management (secrets metadata, write-only values, service tokens). Called directly on the vault's internal
// HTTPS listener (no gateway route: the vault starts before Identity and the gateway). Aspire service discovery
// resolves "configvault-service"; set ConfigVault:ManagementBaseAddress elsewhere.
builder.Services.AddHttpClient("ConfigVaultApi", client =>
{
    var baseAddress = builder.Configuration["ConfigVault:ManagementBaseAddress"] ?? "https://configvault-service";
    client.BaseAddress = new Uri($"{baseAddress.TrimEnd('/')}/");
    client.Timeout = TimeSpan.FromSeconds(30);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

var authenticationEnabled = builder.Configuration.GetValue<bool>("Authentication:Enabled");
if (!authenticationEnabled && !builder.Environment.IsDevelopment())
    throw new InvalidOperationException("Portal authentication cannot be disabled outside Development.");

if (authenticationEnabled)
{
    var authority = builder.Configuration["Authentication:Authority"];
    var clientId = builder.Configuration["Authentication:ClientId"];
    var clientSecret = builder.Configuration["Authentication:ClientSecret"];
    var signedOutRedirectUri = builder.Configuration["Authentication:SignedOutRedirectUri"];
    if (!Uri.TryCreate(authority, UriKind.Absolute, out var authorityUri)
        || authorityUri.Scheme != Uri.UriSchemeHttps
        || string.IsNullOrWhiteSpace(clientId)
        || string.IsNullOrWhiteSpace(clientSecret)
        || !IsLocalReturnUrl(signedOutRedirectUri))
    {
        throw new InvalidOperationException(
            "OIDC authority, client credentials, and the HTTPS signed-out redirect URI must be configured.");
    }
    builder.Services.AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
        })
        .AddCookie(options =>
        {
            options.Cookie.Name = "__Host-Andor.Portal";
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
            options.SlidingExpiration = true;
            options.LoginPath = "/authentication/login";
            options.AccessDeniedPath = "/authentication/access-denied";
        })
        .AddOpenIdConnect(options =>
        {
            options.Authority = authorityUri.AbsoluteUri.TrimEnd('/');
            options.ClientId = clientId;
            options.ClientSecret = clientSecret;
            options.RequireHttpsMetadata = true;
            options.ResponseType = "code";
            options.UsePkce = true;
            options.SaveTokens = true;
            options.GetClaimsFromUserInfoEndpoint = false;
            options.MapInboundClaims = false;
            options.CallbackPath = "/signin-oidc";
            options.SignedOutCallbackPath = "/signout-callback-oidc";
            options.SignedOutRedirectUri = signedOutRedirectUri!;
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("profile");
            options.Scope.Add("email");
            options.Scope.Add("roles");
            options.Scope.Add("users.admin");
            options.Scope.Add("communications.admin");
            options.Scope.Add("configvault.admin");
            options.Scope.Add("subscriptions.admin");
            options.Scope.Add("accounts.admin");
            options.TokenValidationParameters = new TokenValidationParameters
            {
                NameClaimType = "name",
                RoleClaimType = "role"
            };
        });
    builder.Services.AddMemoryCache();
    builder.Services.AddSingleton<ITicketStore, MemoryAuthenticationTicketStore>();
    builder.Services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
        .Configure<ITicketStore>((options, ticketStore) => options.SessionStore = ticketStore);
    builder.Services.AddHttpClient("IdentityApi", client =>
    {
        client.BaseAddress = new Uri($"{authorityUri.AbsoluteUri.TrimEnd('/')}/");
    });
    var administratorGroups = builder.Configuration.GetSection("Authorization:AdministratorGroups").Get<string[]>()
        ?? ["Admin"];
    builder.Services.AddAuthorizationBuilder()
        .SetDefaultPolicy(new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .RequireRole(administratorGroups)
            .Build());
}

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
if (authenticationEnabled)
{
    app.UseAuthentication();
    app.UseAuthorization();
}
app.UseAntiforgery();

app.MapStaticAssets();
if (authenticationEnabled)
{
    app.MapGet("/authentication/login", async (HttpContext context) =>
    {
        var returnUrl = context.Request.Query["returnUrl"].ToString();
        var safeReturnUrl = IsLocalReturnUrl(returnUrl) ? returnUrl : "/";
        if (context.User.Identity?.IsAuthenticated == true)
            return Results.LocalRedirect(safeReturnUrl);

        return Results.Challenge(
            new Microsoft.AspNetCore.Authentication.AuthenticationProperties { RedirectUri = safeReturnUrl },
            [OpenIdConnectDefaults.AuthenticationScheme]);
    }).AllowAnonymous();

    app.MapGet("/authentication/keepalive", (HttpContext context) =>
        context.User.Identity?.IsAuthenticated == true
            ? Results.NoContent()
            : Results.Unauthorized())
        .AllowAnonymous();

    app.MapGet("/authentication/signed-out", () => Results.Redirect("/authentication/login"))
        .AllowAnonymous();

    // A signed-in user without an administrator group (or without the required permission) must not stay on a dead
    // page: end the portal session and the Identity session, then return to the sign-in screen
    // (SignedOutRedirectUri -> /authentication/signed-out -> /authentication/login).
    app.MapGet("/authentication/access-denied", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return context.User.Identity?.IsAuthenticated == true
                ? Results.SignOut(
                    new AuthenticationProperties(),
                    [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme])
                : Results.LocalRedirect("/authentication/login");
        })
        .AllowAnonymous();

    app.MapGet("/api/client-applications", async (
        HttpContext context,
        IHttpClientFactory clients,
        CancellationToken cancellationToken) =>
    {
        var accessToken = await context.GetTokenAsync("access_token").ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return Results.Unauthorized();
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, "v1/client-applications");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await clients.CreateClient("IdentityApi")
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return Results.Content(
            body,
            response.Content.Headers.ContentType?.ToString() ?? "application/json",
            statusCode: (int)response.StatusCode);
    }).RequireAuthorization();

    app.MapPost("/authentication/logout", async (HttpContext context, IAntiforgery antiforgery) =>
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context).ConfigureAwait(false);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest();
        }

        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
        await context.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme).ConfigureAwait(false);
        return Results.Empty;
    }).RequireAuthorization();

    app.MapGet("/api/users", async (
        HttpContext context,
        IHttpClientFactory clients,
        CancellationToken cancellationToken) =>
    {
        var accessToken = await context.GetTokenAsync("access_token").ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return Results.Unauthorized();
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"v1/users/search{context.Request.QueryString}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await clients.CreateClient("IdentityApi")
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return Results.Content(
            body,
            response.Content.Headers.ContentType?.ToString() ?? "application/json",
            statusCode: (int)response.StatusCode);
    }).RequireAuthorization();

    app.MapGet("/api/antiforgery", (HttpContext context, IAntiforgery antiforgery) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        var tokens = antiforgery.GetAndStoreTokens(context);
        return Results.Json(new { token = tokens.RequestToken });
    }).RequireAuthorization();

    app.MapPost("/api/users", async (
        HttpContext context,
        IHttpClientFactory clients,
        IAntiforgery antiforgery,
        CancellationToken cancellationToken) =>
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context).ConfigureAwait(false);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest();
        }

        if (!context.Request.HasJsonContentType())
        {
            return Results.BadRequest();
        }

        var accessToken = await context.GetTokenAsync("access_token").ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return Results.Unauthorized();
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "v1/users")
        {
            Content = new StreamContent(context.Request.Body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await clients.CreateClient("IdentityApi")
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (response.Headers.Location is { } location)
        {
            context.Response.Headers.Location = location.ToString();
        }

        return Results.Content(
            body,
            response.Content.Headers.ContentType?.ToString() ?? "application/json",
            statusCode: (int)response.StatusCode);
    }).RequireAuthorization();

    app.MapPatch("/api/users/{id:guid}/{command}", async (
        Guid id,
        string command,
        HttpContext context,
        IHttpClientFactory clients,
        IAntiforgery antiforgery,
        CancellationToken cancellationToken) =>
    {
        if (command is not ("password" or "disable" or "enable" or "unlock" or "mfa-reset"))
        {
            return Results.NotFound();
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context).ConfigureAwait(false);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest();
        }

        var hasBody = command == "password";
        if (hasBody && !context.Request.HasJsonContentType())
        {
            return Results.BadRequest();
        }

        var accessToken = await context.GetTokenAsync("access_token").ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            return Results.Unauthorized();
        }

        var identityCommand = command == "mfa-reset" ? "mfa/reset" : command;
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"v1/users/{id:D}/{identityCommand}");
        if (hasBody)
        {
            request.Content = new StreamContent(context.Request.Body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await clients.CreateClient("IdentityApi")
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
        {
            return Results.NoContent();
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return Results.Content(
            body,
            response.Content.Headers.ContentType?.ToString() ?? "application/json",
            statusCode: (int)response.StatusCode);
    }).RequireAuthorization();

    // Group membership. Identity re-checks in its database that the caller is an active administrator and refuses
    // changes to the caller's own groups; the portal only forwards.
    app.MapGet("/api/groups", (HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Get, "v1/groups", cancellationToken)).RequireAuthorization();
    app.MapGet("/api/users/{id:guid}/groups", (Guid id, HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Get, $"v1/users/{id:D}/groups", cancellationToken)).RequireAuthorization();
    app.MapPut("/api/users/{id:guid}/groups/{group}", (Guid id, string group, HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => IsGroupName(group)
            ? ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Put, $"v1/users/{id:D}/groups/{Uri.EscapeDataString(group)}", cancellationToken)
            : Task.FromResult(Results.NotFound())).RequireAuthorization();
    app.MapDelete("/api/users/{id:guid}/groups/{group}", (Guid id, string group, HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => IsGroupName(group)
            ? ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Delete, $"v1/users/{id:D}/groups/{Uri.EscapeDataString(group)}", cancellationToken)
            : Task.FromResult(Results.NotFound())).RequireAuthorization();

    var externalProviders = app.MapGroup("/api/external-providers").RequireAuthorization();
    externalProviders.MapGet("/", (HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Get, "v1/external-providers", cancellationToken));
    externalProviders.MapPost("/", (HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Post, "v1/external-providers", cancellationToken));
    externalProviders.MapPost("/test-connection", (HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Post, "v1/external-providers/test-connection", cancellationToken));
    externalProviders.MapPost("/{provider}/mappings/test", (string provider, HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Post, $"v1/external-providers/{Uri.EscapeDataString(provider)}/mappings/test", cancellationToken));
    externalProviders.MapPut("/{provider}/settings", (string provider, HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Put, $"v1/external-providers/{Uri.EscapeDataString(provider)}/settings", cancellationToken));
    externalProviders.MapDelete("/{provider}", (string provider, HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Delete, $"v1/external-providers/{Uri.EscapeDataString(provider)}", cancellationToken));
    externalProviders.MapPut("/{provider}", (string provider, HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Put, $"v1/external-providers/{Uri.EscapeDataString(provider)}", cancellationToken));
    externalProviders.MapGet("/{provider}/mappings", (string provider, HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Get, $"v1/external-providers/{Uri.EscapeDataString(provider)}/mappings", cancellationToken));
    externalProviders.MapPost("/{provider}/mappings", (string provider, HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Post, $"v1/external-providers/{Uri.EscapeDataString(provider)}/mappings", cancellationToken));
    externalProviders.MapPut("/{provider}/mappings/{id:guid}", (string provider, Guid id, HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Put, $"v1/external-providers/{Uri.EscapeDataString(provider)}/mappings/{id:D}", cancellationToken));
    externalProviders.MapDelete("/{provider}/mappings/{id:guid}", (string provider, Guid id, HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Delete, $"v1/external-providers/{Uri.EscapeDataString(provider)}/mappings/{id:D}", cancellationToken));
}

// Read-only audit trail. Identity authorizes the call (users.admin scope); the query string carries the filters.
app.MapGet("/api/audit", (HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
    => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Get, $"v1/audit{context.Request.QueryString}", cancellationToken)).RequireAuthorization();

var communications = app.MapGroup("/api/communications").RequireAuthorization();
// Version segment of the Communications REST API.
const string cv = "v1/";
communications.MapGet("/notification-types", (HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Get, cv + "notification-types", ct, "CommunicationsApi"));
communications.MapPost("/notification-types", (HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Post, cv + "notification-types", ct, "CommunicationsApi"));
communications.MapGet("/categories", (HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Get, cv + "notification-types/categories", ct, "CommunicationsApi"));
communications.MapGet("/notification-types/{id:guid}/editor", (Guid id, HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Get, $"{cv}notification-types/{id:D}/editor", ct, "CommunicationsApi"));
communications.MapPut("/notification-types/{id:guid}/draft", (Guid id, HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Put, $"{cv}notification-types/{id:D}/draft", ct, "CommunicationsApi"));
communications.MapDelete("/notification-types/{id:guid}/draft", (Guid id, HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Delete, $"{cv}notification-types/{id:D}/draft", ct, "CommunicationsApi"));
communications.MapPost("/notification-types/{id:guid}/publish", (Guid id, HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Post, $"{cv}notification-types/{id:D}/publish", ct, "CommunicationsApi"));
communications.MapPost("/notification-types/{id:guid}/test-send", (Guid id, HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Post, $"{cv}notification-types/{id:D}/test-send", ct, "CommunicationsApi"));
// The bell: the signed-in user's in-app messages (the API scopes them by the token's user id).
communications.MapGet("/messages", (HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Get, $"{cv}communications/messages{c.Request.QueryString}", ct, "CommunicationsApi"));
communications.MapGet("/test-sends", (HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Get, cv + "notifications?trigger=admin_test_send&sinceDays=7&perPage=20", ct, "CommunicationsApi"));

// ConfigVault: the browser only talks to these BFF routes; values are write-only and tokens are shown once.
var vault = app.MapGroup("/api/vault").RequireAuthorization();
vault.MapGet("/", (HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToVaultAsync(c, f, a, HttpMethod.Get, "v1/vault/management", ct));
vault.MapPut("/secrets/{name}/value", (string name, HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => IsVaultName(name) ? ForwardToVaultAsync(c, f, a, HttpMethod.Put, $"v1/vault/management/secrets/{name}/value", ct) : Task.FromResult(Results.NotFound()));
vault.MapPut("/secrets/{name}/access", (string name, HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => IsVaultName(name) ? ForwardToVaultAsync(c, f, a, HttpMethod.Put, $"v1/vault/management/secrets/{name}/access", ct) : Task.FromResult(Results.NotFound()));
vault.MapPost("/services/{service}/tokens", (string service, HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => IsVaultName(service) ? ForwardToVaultAsync(c, f, a, HttpMethod.Post, $"v1/vault/management/services/{service}/tokens", ct) : Task.FromResult(Results.NotFound()));
vault.MapPost("/tokens/{id:guid}/revoke", (Guid id, HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToVaultAsync(c, f, a, HttpMethod.Post, $"v1/vault/management/tokens/{id:D}/revoke", ct));

// Plans and account roles (ADR-0010). The services authorize (scope + Admin group), validate and audit; the portal
// only forwards. X-Changed-By is the display name kept in the change history, never used for authorization.
var plans = app.MapGroup("/api/plans").RequireAuthorization();
plans.MapGet("/", (HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Get, "v1/plans", ct, "SubscriptionsApi"));
plans.MapPut("/", (HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Put, "v1/plans", ct, "SubscriptionsApi"));
plans.MapGet("/changes", (HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Get, "v1/plans/changes?take=20", ct, "SubscriptionsApi"));

var accountRoles = app.MapGroup("/api/account-roles").RequireAuthorization();
accountRoles.MapGet("/", (HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Get, "v1/account-roles", ct, "AccountsApi"));
accountRoles.MapGet("/changes", (HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => ForwardToIdentityAsync(c, f, a, HttpMethod.Get, "v1/account-roles/changes?take=20", ct, "AccountsApi"));
accountRoles.MapPut("/{role}", (string role, HttpContext c, IHttpClientFactory f, IAntiforgery a, CancellationToken ct)
    => IsRoleName(role)
        ? ForwardToIdentityAsync(c, f, a, HttpMethod.Put, $"v1/account-roles/{role}", ct, "AccountsApi")
        : Task.FromResult(Results.NotFound()));

var razorComponents = app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
if (authenticationEnabled)
    razorComponents.RequireAuthorization();

app.MapDefaultEndpoints();

await app.RunAsync();

static async Task<IResult> ForwardToIdentityAsync(
    HttpContext context,
    IHttpClientFactory clients,
    IAntiforgery antiforgery,
    HttpMethod method,
    string path,
    CancellationToken cancellationToken,
    string clientName = "IdentityApi")
{
    var hasBody = method == HttpMethod.Post || method == HttpMethod.Put;
    if (method != HttpMethod.Get)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context).ConfigureAwait(false);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.BadRequest();
        }

        if (hasBody && !context.Request.HasJsonContentType())
        {
            return Results.BadRequest();
        }
    }

    var accessToken = await context.GetTokenAsync("access_token").ConfigureAwait(false);
    if (string.IsNullOrWhiteSpace(accessToken))
    {
        return Results.Unauthorized();
    }

    using var request = new HttpRequestMessage(method, path);
    if (hasBody)
    {
        request.Content = new StreamContent(context.Request.Body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
    }

    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
    if (clientName is "CommunicationsApi" or "SubscriptionsApi" or "AccountsApi"
        && !string.IsNullOrWhiteSpace(context.User.Identity?.Name))
    {
        // Shown as "last changed by" in the template editor; never used for authorization.
        request.Headers.TryAddWithoutValidation("X-Changed-By", Uri.EscapeDataString(context.User.Identity.Name));
    }

    using var response = await clients.CreateClient(clientName)
        .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
        .ConfigureAwait(false);
    if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
    {
        return Results.NoContent();
    }

    var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    return Results.Content(
        body,
        response.Content.Headers.ContentType?.ToString() ?? "application/json",
        statusCode: (int)response.StatusCode);
}

static Task<IResult> ForwardToVaultAsync(HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery,
    HttpMethod method, string path, CancellationToken cancellationToken)
{
    // Responses may carry a one-time service token: never cache them.
    context.Response.Headers.CacheControl = "no-store";
    return ForwardToIdentityAsync(context, clients, antiforgery, method, path, cancellationToken, "ConfigVaultApi");
}

static bool IsVaultName(string value) => value.Length is > 0 and <= 128
    && char.IsAsciiLetterOrDigit(value[0])
    && value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.');

static bool IsRoleName(string value) => value.Length is > 0 and <= 32 && value.All(c => c is >= 'a' and <= 'z' or '_');

static bool IsGroupName(string value) => value.Length is > 0 and <= 128
    && value.Trim().Length == value.Length
    && !value.Any(c => char.IsControl(c) || c is '/' or '\\');

static bool IsLocalReturnUrl(string? value) =>
    !string.IsNullOrWhiteSpace(value)
    && value[0] == '/'
    && !value.StartsWith("//", StringComparison.Ordinal)
    && !value.StartsWith("/\\", StringComparison.Ordinal);

/// <summary>Entry point; public for WebApplicationFactory-based tests.</summary>
public partial class Program;