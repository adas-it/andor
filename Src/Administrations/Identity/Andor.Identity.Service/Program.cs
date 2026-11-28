using Andor.Admin.SharedUi;
using Andor.Identity.Binder;
using Andor.Identity.Service.Components;
using Microsoft.OpenApi;
using Andor.ConfigVault.Client;

var builder = WebApplication.CreateBuilder(args);

// Secrets (connection strings, Service Bus keys, client secrets) come from ConfigVault. Must run before
// anything reads configuration. Bootstrap settings: ConfigVault:Url + ConfigVault:Token (supplied by Aspire).
await builder.Configuration.AddConfigVaultAsync();

builder.Services.AddSharedUi();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "Andor Users API", Version = "v1" });

    var authority = builder.Configuration["OpenIddict:Authority"] ?? "https://localhost:7116";
    var clientId = builder.Configuration.GetSection("OpenIddictClients:WebApp")["ClientId"] ?? "web-app";

    options.AddSecurityDefinition("oauth2", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.OAuth2,
        Flows = new OpenApiOAuthFlows
        {
            AuthorizationCode = new OpenApiOAuthFlow
            {
                AuthorizationUrl = new Uri($"{authority}/connect/authorize"),
                TokenUrl = new Uri($"{authority}/connect/token"),
                Scopes = new Dictionary<string, string>
                {
                    { "openid", "OpenID" },
                    { "profile", "Profile" },
                    { "email", "Email" }
                }
            }
        }
    });

    options.AddSecurityRequirement(_ => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("oauth2")] = ["openid", "profile", "email"]
    });
});

builder.UseIdentity();

var app = builder.Build();

await app.InitializeIdentityAsync();

if (app.Environment.IsDevelopment())
{
    var clientId = app.Configuration.GetSection("OpenIddictClients:WebApp")["ClientId"] ?? "web-app";

    _ = app.UseSwagger();
    _ = app.UseSwaggerUI(o =>
    {
        o.SwaggerEndpoint("/swagger/v1/swagger.json", "Andor Users API v1");
        o.OAuthClientId(clientId);
        o.OAuthAppName("Andor Users - Swagger");
        o.OAuthUsePkce();
    });
}

app.UseForwardedHeaders();

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseCors("AllowSwaggerOrigins");
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapControllers();
app.MapDefaultControllerRoute();
app.MapRazorComponents<ProviderApp>()
    .AddInteractiveServerRenderMode();

app.Run();
