using Andor.Authentication.Jwt;
using Andor.Authorizations.Application;
using Andor.ConfigVault.Client;
using Andor.Documentation.Swagger;
using Andor.Foundation.Binder;
using Andor.Foundation.ServerServices;
using Andor.ServiceDefaults;
using Andor.Subscriptions.Binder;
using Andor.Subscriptions.Service;
using Asp.Versioning.ApiExplorer;

var builder = WebApplication.CreateBuilder(args);

// Secrets (connection string, Service Bus) come from ConfigVault and must load before anything reads configuration.
await builder.Configuration.AddConfigVaultAsync();

builder.AddServiceDefaults();

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.AddSwagger();

builder.AddFoundationCors();

builder.Services.ConfigureJwt(builder.Configuration);

builder.UseAkkaModules("AndorSubscriptionsSystem");

builder.UseSubscriptions(builder.Configuration);

builder.Services.UseAuthorizations();

builder.Services.AddSubscriptionPolicies(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();

app.UseCustomSwagger(app.Services.GetRequiredService<IApiVersionDescriptionProvider>(), app.Configuration);

app.UseHttpsRedirection();

app.UseFoundationCors();

app.MapDefaultEndpoints();

app.UseAuthentication();

app.UseAuthorization();

app.MapControllers();

await app.ApplySubscriptionsMigrationsAsync();

await app.RunAsync();

public partial class Program;
