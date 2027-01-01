using Andor.Accounts.RestApi.Mcp;
using Andor.Accounts.Application;
using Andor.Accounts.Binder;
using Andor.Accounts.RestApi;
using Andor.Accounts.Service;
using Andor.Accounts.Service.Consumers;
using Andor.Authentication.Jwt;
using Andor.Authorizations.Application;
using Andor.Documentation.Swagger;
using Andor.Foundation.Binder;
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

// Add services to the container.
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.AddSwagger();

builder.Services.ConfigureJwt(builder.Configuration);

builder.UseAkkaModules("AndorAccountsSystem");

builder.UseAccounts(builder.Configuration);

builder.Services.UseAuthorizations();

builder.Services.AddAccountsPolicies(builder.Configuration);

// Anonymous invite preview (Epic #278): a global cap here, the per-client limit is at the edge.
builder.Services.AddInviteRateLimits();

// Larito's chat: questions per user (each one calls a paid model).
builder.Services.AddAssistantRateLimits();

// Lemven's MCP server: Claude reads the person's accounts with a read-only token (docs/docs/domains/mcp.md).
builder.Services.AddLemvenMcp(builder.Configuration);

// Plans and subscriptions from the Subscriptions module (ADR-0010): keeps the local copies used by IEntitlementService.
builder.Services.Configure<EntitlementsSyncSubscriptionOptions>(
    builder.Configuration.GetSection(EntitlementsSyncSubscriptionOptions.SectionName));

builder.Services.AddHostedService<EntitlementsSyncConsumer>();

// Trial-ending notices from the Subscriptions topic: sends RequestNotification to Communications.
builder.Services.Configure<TrialEndingNoticeSubscriptionOptions>(
    builder.Configuration.GetSection(TrialEndingNoticeSubscriptionOptions.SectionName));
builder.Services.AddScoped<TrialEndingNoticeHandler>();
builder.Services.AddHostedService<TrialEndingNoticeConsumer>();

// Members' display names from the Users module (card holder, "lançado por", movement history).
builder.Services.Configure<MemberProfileSyncSubscriptionOptions>(
    builder.Configuration.GetSection(MemberProfileSyncSubscriptionOptions.SectionName));

builder.Services.AddHostedService<MemberProfileSyncConsumer>();

// Names of members that never got a UserCreated event: read from Users with the caller's own token (Aspire: user-service).
builder.Services.AddHttpClient<UsersDirectory>(client =>
    client.BaseAddress = new Uri(builder.Configuration[UsersDirectory.BaseUrlKey] ?? UsersDirectory.DefaultBaseUrl));

// "Deactivate my user": Identity is the issuer of the tokens this service already accepts.
builder.Services.AddHttpClient<Andor.Accounts.Application.IIdentityDeactivation, IdentityDeactivation>(client =>
{
    client.BaseAddress = IdentityDeactivation.BaseAddress(builder.Configuration["IdentityProvider:Authority"]);
});

builder.Services.AddScoped<PersonalAccountProvisioner>();
builder.Services.AddScoped<SignupInviteAcceptor>();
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

// One consumer per job on the events of the movements and the account.
builder.Services.Configure<MovementHistorySubscriptionOptions>(
    builder.Configuration.GetSection(MovementHistorySubscriptionOptions.SectionName));
builder.Services.AddHostedService<MovementHistoryConsumer>();

builder.Services.Configure<AccountHistorySubscriptionOptions>(
    builder.Configuration.GetSection(AccountHistorySubscriptionOptions.SectionName));
builder.Services.AddHostedService<AccountHistoryConsumer>();

builder.Services.Configure<MovementNoticesSubscriptionOptions>(
    builder.Configuration.GetSection(MovementNoticesSubscriptionOptions.SectionName));
builder.Services.AddHostedService<MovementNoticesConsumer>();

builder.Services.Configure<CardInvoicesSubscriptionOptions>(
    builder.Configuration.GetSection(CardInvoicesSubscriptionOptions.SectionName));
builder.Services.AddHostedService<CardInvoicesConsumer>();

builder.Services.Configure<AccountRealtimeSubscriptionOptions>(
    builder.Configuration.GetSection(AccountRealtimeSubscriptionOptions.SectionName));
builder.Services.AddHostedService<AccountRealtimeConsumer>();

builder.Services.Configure<AutoRealizedNoticesSubscriptionOptions>(
    builder.Configuration.GetSection(AutoRealizedNoticesSubscriptionOptions.SectionName));
builder.Services.AddHostedService<AutoRealizedMovementNoticesConsumer>();

builder.Services.Configure<ImportedRecurrencesSubscriptionOptions>(
    builder.Configuration.GetSection(ImportedRecurrencesSubscriptionOptions.SectionName));
builder.Services.AddHostedService<ImportedRecurrencesConsumer>();

builder.Services.Configure<ReceiptRealizerSubscriptionOptions>(
    builder.Configuration.GetSection(ReceiptRealizerSubscriptionOptions.SectionName));
builder.Services.AddHostedService<ReceiptAttachmentRealizerConsumer>();

builder.Services.Configure<UpgradeRequestNoticesSubscriptionOptions>(
    builder.Configuration.GetSection(UpgradeRequestNoticesSubscriptionOptions.SectionName));
builder.Services.AddHostedService<UpgradeRequestNoticesConsumer>();

// "Repeat every month": planned movements of the next months + card purchases realized on their day.
builder.Services.AddHostedService<Andor.Accounts.Service.Jobs.RecurringMovementJob>();

// Larito, the personal assistant: realizes the planned movements set to realize themselves and sends the morning notices.
builder.Services.AddHostedService<Andor.Accounts.Service.Jobs.PlannedMovementsJob>();

// Encrypts the text that is still plain in the database (only when Encryption:DataKey is set).
builder.Services.AddHostedService(sp => new Andor.Foundation.Infrastructure.Encryption.EncryptionBackfillJob<Andor.Accounts.Infrastructure.Context.AccountsContext>(
    sp.GetRequiredService<IServiceScopeFactory>(), Andor.Accounts.Infrastructure.EncryptedColumns.All,
    sp.GetRequiredService<ILogger<Andor.Foundation.Infrastructure.Encryption.EncryptionBackfillJob<Andor.Accounts.Infrastructure.Context.AccountsContext>>>()));

var app = builder.Build();

// Configure the HTTP request pipeline.
app.UseExceptionHandler();

app.UseCustomSwagger(
    app.Services.GetRequiredService<IApiVersionDescriptionProvider>(),
    app.Configuration);

app.UseHttpsRedirection();

app.MapDefaultEndpoints();

app.UseAccountHubToken();

app.UseLemvenMcpChallenge();
app.UseAuthentication();

app.UseAuthorization();

app.UseRateLimiter();

// Members seeded as "Membro" get their name from the token on their next request.
app.UseMiddleware<MemberProfileFromTokenMiddleware>();

app.MapControllers();
app.MapLemvenMcp();

// Real time of the accounts (AccountHub): movements, balance, categories, members as they are saved.
app.MapAccountHub();

await app.ApplyAccountsMigrationsAsync();

await app.SeedDefaultCurrencyAsync();

await app.RunAsync();
