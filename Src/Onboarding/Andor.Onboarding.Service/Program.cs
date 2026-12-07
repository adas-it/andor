using Andor.Authentication.Jwt;
using Andor.Authorizations.Application;
using Andor.Documentation.Swagger;
using Andor.Foundation.Binder;
using Andor.Onboarding.Binder;
using Andor.Onboarding.RestApi;
using Andor.Onboarding.Service.Consumers;
using Andor.ServiceDefaults;
using Asp.Versioning.ApiExplorer;
using Andor.ConfigVault.Client;

var builder = WebApplication.CreateBuilder(args);

// Secrets (connection strings, Service Bus keys, client secrets) come from ConfigVault. Must run before
// anything reads configuration. Bootstrap settings: ConfigVault:Url + ConfigVault:Token (supplied by Aspire).
await builder.Configuration.AddConfigVaultAsync();

// Add service defaults & Aspire client integrations.
builder.AddServiceDefaults();

// Add services to the container.

builder.Services.AddControllers();

// Add services to the container.
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.AddSwagger();

builder.Services.ConfigureJwt(builder.Configuration);

builder.UseAkkaModules("AndorOnboardingSystem");

builder.UseOnboarding(builder.Configuration);

builder.Services.UseAuthorizations();

// Anonymous sign-up from an invite link (Epic #278): a global cap here, the per-client limit is at the edge.
builder.Services.AddSignupRateLimits();

builder.Services.Configure<UserVerifiedSubscriptionOptions>(
    builder.Configuration.GetSection(UserVerifiedSubscriptionOptions.SectionName));

builder.Services.Configure<UserCreatedSubscriptionOptions>(
    builder.Configuration.GetSection(UserCreatedSubscriptionOptions.SectionName));

builder.Services.Configure<UserProvisioningRequestSubscriptionOptions>(
    builder.Configuration.GetSection(UserProvisioningRequestSubscriptionOptions.SectionName));

builder.Services.AddHostedService<SignupCodeGeneratedConsumer>();
builder.Services.AddHostedService<UserCreatedConsumer>();
builder.Services.AddHostedService<UserProvisioningRequestConsumer>();

var app = builder.Build();

// Configure the HTTP request pipeline.
app.UseExceptionHandler();

app.UseCustomSwagger(
    app.Services.GetRequiredService<IApiVersionDescriptionProvider>(),
    app.Configuration);

app.UseHttpsRedirection();

app.MapDefaultEndpoints();

app.UseAuthentication();

app.UseAuthorization();

app.UseRateLimiter();

app.MapControllers();

await app.ApplyOnboardingMigrationsAsync();

await app.RunAsync();
