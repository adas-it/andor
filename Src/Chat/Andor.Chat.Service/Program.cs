using Andor.Authentication.Jwt;
using Andor.Authorizations.Application;
using Andor.Chat.Binder;
using Andor.ConfigVault.Client;
using Andor.Documentation.Swagger;
using Andor.Foundation.Binder;
using Andor.Foundation.ServerServices;
using Andor.ServiceDefaults;
using Asp.Versioning.ApiExplorer;

var builder = WebApplication.CreateBuilder(args);

// Secrets (database, Service Bus, Azure SignalR) come from ConfigVault and must load before anything reads configuration.
await builder.Configuration.AddConfigVaultAsync();

builder.AddServiceDefaults();

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.AddSwagger();

builder.AddFoundationCors();

builder.Services.ConfigureJwt(builder.Configuration);

builder.UseAkkaModules("AndorChatSystem");

builder.UseChat(builder.Configuration);

builder.Services.UseAuthorizations();

var app = builder.Build();

app.UseExceptionHandler();

app.UseCustomSwagger(app.Services.GetRequiredService<IApiVersionDescriptionProvider>(), app.Configuration);

app.UseHttpsRedirection();

app.UseFoundationCors();

app.MapDefaultEndpoints();

app.UseChatHubToken();

app.UseAuthentication();

app.UseAuthorization();

app.MapControllers();

app.MapChatHub();

await app.ApplyChatMigrationsAsync();

await app.RunAsync();

public partial class Program;
