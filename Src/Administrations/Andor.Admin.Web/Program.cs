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

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddSharedUi();
builder.Services.AddShell(builder.Configuration);
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddLocalization();
builder.Services.AddScoped<WebText>();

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
        ?? ["Administrador", "Administrador Senior"];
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

    app.MapGet("/authentication/access-denied", () => Results.Text(
            "Your account is not a member of an administrator group. Sign out and sign in with an administrator account.",
            statusCode: StatusCodes.Status403Forbidden))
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

    var externalProviders = app.MapGroup("/api/external-providers").RequireAuthorization();
    externalProviders.MapGet("/", (HttpContext context, IHttpClientFactory clients, IAntiforgery antiforgery, CancellationToken cancellationToken)
        => ForwardToIdentityAsync(context, clients, antiforgery, HttpMethod.Get, "v1/external-providers", cancellationToken));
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

var razorComponents = app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
if (authenticationEnabled)
    razorComponents.RequireAuthorization();

app.MapDefaultEndpoints();

app.Run();

static async Task<IResult> ForwardToIdentityAsync(
    HttpContext context,
    IHttpClientFactory clients,
    IAntiforgery antiforgery,
    HttpMethod method,
    string path,
    CancellationToken cancellationToken)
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
}

static bool IsLocalReturnUrl(string? value) =>
    !string.IsNullOrWhiteSpace(value)
    && value[0] == '/'
    && !value.StartsWith("//", StringComparison.Ordinal)
    && !value.StartsWith("/\\", StringComparison.Ordinal);

/// <summary>Entry point; public for WebApplicationFactory-based tests.</summary>
public partial class Program;