using Andor.Communications.RestApi;
using Andor.Authentication.Jwt;
using Andor.Authorizations.Application;
using Andor.Communications.Binder;
using Andor.Communications.Service;
using Andor.Communications.Service.Consumers;
using Andor.Documentation.Swagger;
using Andor.Foundation.Binder;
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

builder.UseAkkaModules("AndorCommunicationsSystem");

builder.UseCommunications(builder.Configuration);

builder.Services.UseAuthorizations();

builder.Services.AddCommunicationPolicies(builder.Configuration);

builder.Services.AddContactRateLimits();

builder.Services.AddOptions<RecipientSyncSubscriptionOptions>()
    .Bind(builder.Configuration.GetSection(RecipientSyncSubscriptionOptions.SectionName));

builder.Services.AddHostedService<RecipientSyncConsumer>();

builder.Services.AddOptions<RequestNotificationQueueOptions>()
    .Bind(builder.Configuration.GetSection(RequestNotificationQueueOptions.SectionName));
builder.Services.AddHostedService<RequestNotificationConsumer>();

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

// after authentication: the limit is per user
app.UseRateLimiter();

app.MapControllers();

await app.ApplyCommunicationMigrationsAsync();

await app.RunAsync();
