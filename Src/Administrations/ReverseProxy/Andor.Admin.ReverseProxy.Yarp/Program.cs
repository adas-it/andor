using Andor.Admin.ReverseProxy.Yarp;

const string CorsPolicyName = "AllowConfiguredOrigins";

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddServiceDiscovery();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];

builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicyName, policy => policy
        .WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod());
});

// Per-client limits of the anonymous invite endpoints (Epic #278), keyed on the client address App Service forwards.
builder.Services.AddClientAddressFromAppService();
builder.Services.AddEdgeRateLimits();

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver();


var app = builder.Build();

// First, so the rate limiter and the forwarded X-Forwarded-For see the client's address, not the front end's.
app.UseForwardedHeaders();

app.UseHttpsRedirection();

// Must run before MapReverseProxy so CORS preflight (OPTIONS) requests are answered here
// instead of being forwarded downstream, and so the actual proxied response gets the
// Access-Control-Allow-Origin header the browser needs.
app.UseCors(CorsPolicyName);

// After CORS, so a 429 still carries the CORS headers and the browser can read it; preflights never reach the limiter.
app.UseRateLimiter();

app.MapReverseProxy();

await app.RunAsync();
