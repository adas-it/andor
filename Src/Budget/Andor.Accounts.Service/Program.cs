using Andor.Accounts.Application;
using Andor.Accounts.Binder;
using Andor.Accounts.Service;
using Andor.Accounts.Service.Consumers;
using Andor.Accounts.Service.WebSockets;
using Andor.Authentication.Jwt;
using Andor.Authorizations.Application;
using Andor.Documentation.Swagger;
using Andor.Foundation.Binder;
using Andor.Foundation.ServerServices;
using Andor.ServiceDefaults;
using Asp.Versioning.ApiExplorer;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;
using Andor.ConfigVault.Client;

var builder = WebApplication.CreateBuilder(args);

// Secrets (connection strings, Service Bus keys, client secrets) come from ConfigVault. Must run before
// anything reads configuration. Bootstrap settings: ConfigVault:Url + ConfigVault:Token (supplied by Aspire).
await builder.Configuration.AddConfigVaultAsync();

// Add service defaults & Aspire client integrations.
builder.AddServiceDefaults();

// Add services to the container.

builder.Services.AddControllers();

builder.Services.AddSingleton<IWebSocketMessage, WebSocketMessages>();

// Add services to the container.
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.AddSwagger();

builder.AddFoundationCors();

builder.Services.ConfigureJwt(builder.Configuration);

builder.UseAkkaModules("AndorAccountsSystem");

builder.UseAccounts(builder.Configuration);

builder.Services.UseAuthorizations();

builder.Services.AddAccountsPolicies(builder.Configuration);

// Plans and subscriptions from the Subscriptions module (ADR-0010): keeps the local copies used by IEntitlementService.
builder.Services.Configure<EntitlementsSyncSubscriptionOptions>(
    builder.Configuration.GetSection(EntitlementsSyncSubscriptionOptions.SectionName));

builder.Services.AddHostedService<EntitlementsSyncConsumer>();

// Members' display names from the Users module (card holder, "lançado por", movement history).
builder.Services.Configure<MemberProfileSyncSubscriptionOptions>(
    builder.Configuration.GetSection(MemberProfileSyncSubscriptionOptions.SectionName));

builder.Services.AddHostedService<MemberProfileSyncConsumer>();

// Names of members that never got a UserCreated event: read from Users with the caller's own token (Aspire: user-service).
builder.Services.AddHttpClient<UsersDirectory>(client =>
    client.BaseAddress = new Uri(builder.Configuration[UsersDirectory.BaseUrlKey] ?? UsersDirectory.DefaultBaseUrl));

builder.Services.AddScoped<AccountProvisioningHandler>();
builder.Services.AddOptions<AccountProvisioningQueueOptions>()
    .Bind(builder.Configuration.GetSection(AccountProvisioningQueueOptions.SectionName));

// Keyed, separate from the shared ServiceBusClient this app publishes its own events through:
// this queue is meant to carry a Listen-only SAS scoped to just "request-account-creation".
builder.Services.AddKeyedSingleton(AccountProvisioningConsumer.ClientKey, (serviceProvider, _) =>
{
    var options = serviceProvider.GetRequiredService<IOptions<AccountProvisioningQueueOptions>>().Value;

    var clientOptions = new ServiceBusClientOptions
    {
        TransportType = ServiceBusTransportType.AmqpWebSockets,
    };

    if (!string.IsNullOrWhiteSpace(options.ConnectionString))
    {
        return new ServiceBusClient(options.ConnectionString, clientOptions);
    }

    var credentialOptions = new DefaultAzureCredentialOptions();

    if (builder.Environment.IsDevelopment())
    {
        credentialOptions.ExcludeManagedIdentityCredential = true;
        credentialOptions.ExcludeWorkloadIdentityCredential = true;
    }

    return new ServiceBusClient(
        options.FullyQualifiedNamespace,
        new DefaultAzureCredential(credentialOptions),
        clientOptions);
});

builder.Services.AddHostedService<AccountProvisioningConsumer>();

builder.Services.Configure<AccountCreatedSubscriptionOptions>(
    builder.Configuration.GetSection(AccountCreatedSubscriptionOptions.SectionName));

builder.Services.AddHostedService<AccountCreatedConsumer>();

builder.Services.Configure<CashFlowProjectionSubscriptionOptions>(
    builder.Configuration.GetSection(CashFlowProjectionSubscriptionOptions.SectionName));

builder.Services.AddHostedService<CashFlowProjectionConsumer>();

// "Repetir todo mês": planned movements of the next months + card purchases realized on their day.
builder.Services.AddHostedService<Andor.Accounts.Service.Jobs.RecurringMovementJob>();

var app = builder.Build();

app.UseWebSockets();

app.Use(async (context, next) =>
{
    if (context.Request.Path == "/ws")
    {
        if (context.WebSockets.IsWebSocketRequest)
        {
            var clientId = context.Request.Query["id"].ToString();
            var sessionId = context.Request.Query["sessionId"].ToString();

            if (string.IsNullOrEmpty(clientId) is false && string.IsNullOrEmpty(sessionId) is false)
            {
                var webSocket = await context.WebSockets.AcceptWebSocketAsync();
                WebSocketMessages.WebSocketConnections.Add(new WebSocketMessages.WebSocketConnection(Guid.Parse(clientId),
                    Guid.Parse(sessionId),
                    webSocket));

                await Class.EchoWebSocket(Guid.Parse(clientId), Guid.Parse(sessionId), webSocket, WebSocketMessages.WebSocketConnections);
            }
        }
        else
        {
            context.Response.StatusCode = 400;
        }
    }
    else
    {
        await next();
    }
});

// Configure the HTTP request pipeline.
app.UseExceptionHandler();

app.UseCustomSwagger(
    app.Services.GetRequiredService<IApiVersionDescriptionProvider>(),
    app.Configuration);

app.UseHttpsRedirection();

app.UseFoundationCors();

app.MapDefaultEndpoints();

app.UseAuthentication();

app.UseAuthorization();

// Members seeded as "Membro" get their name from the token on their next request.
app.UseMiddleware<MemberProfileFromTokenMiddleware>();

app.MapControllers();

await app.ApplyAccountsMigrationsAsync();

await app.SeedDefaultCurrencyAsync();

app.Run();
