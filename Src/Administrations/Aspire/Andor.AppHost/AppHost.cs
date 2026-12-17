var builder = DistributedApplication.CreateBuilder(args);

// ConfigVault starts first: every service below loads its secrets from it at startup. Its own database connection,
// encryption certificate and Service Bus settings come from the vault service's protected configuration.
var configVault = builder.AddProject<Projects.Andor_ConfigVault_Service>("configvault-service", launchProfileName: "https")
    .WithHttpHealthCheck("/health");

// Supplies ConfigVault:Url + ConfigVault:Token. Tokens are secret parameters in the AppHost User Secrets
// (Parameters:configvault-<service>-token), printed once by `--vault-provision` or issued in the Admin portal.
IResourceBuilder<ProjectResource> WithVault(IResourceBuilder<ProjectResource> resource, string service)
    => resource
        .WithEnvironment("ConfigVault__Url", configVault.GetEndpoint("https"))
        .WithEnvironment("ConfigVault__Token", builder.AddParameter($"configvault-{service}-token", secret: true))
        .WaitFor(configVault);

var userIdentityApi = WithVault(builder.AddProject<Projects.Andor_Identity_Service>("user-identity"), "identity");

var userServiceApi = WithVault(builder.AddProject<Projects.Andor_Users_Service>("user-service"), "users")
    .WithHttpHealthCheck("/health");

var accountsApi = WithVault(builder.AddProject<Projects.Andor_Accounts_Service>("accounts-api"), "accounts")
    .WithHttpHealthCheck("/health")
    // Members' names that never came through the Users topic are read from Users (UsersDirectory).
    .WithReference(userServiceApi);

var assetsApi = WithVault(builder.AddProject<Projects.Andor_Assets_Service>("assets-service"), "assets")
    .WithHttpHealthCheck("/health")
    .WithReference(accountsApi)
    .WaitFor(accountsApi);

var goalsApi = WithVault(builder.AddProject<Projects.Andor_Goals_Service>("goals-service"), "goals")
    .WithHttpHealthCheck("/health")
    .WithReference(accountsApi)
    .WithReference(assetsApi)
    .WaitFor(accountsApi)
    .WaitFor(assetsApi);

var tasksApi = WithVault(builder.AddProject<Projects.Andor_Tasks_Service>("tasks-service"), "tasks")
    .WithHttpHealthCheck("/health")
    .WithReference(accountsApi)
    .WaitFor(accountsApi);

var communicationsApi = WithVault(builder.AddProject<Projects.Andor_Communications_Service>("communications-api"), "communications")
    .WithHttpHealthCheck("/health");

// Plans, subscriptions and entitlements (ADR-0010). Budget reads entitlements from it.
var subscriptionsApi = WithVault(builder.AddProject<Projects.Andor_Subscriptions_Service>("subscriptions-api"), "subscriptions")
    .WithHttpHealthCheck("/health");

// Chat of the accounts (spec chat-conta): REST + SignalR hub. Reads membership and movements from Accounts.
var chatApi = WithVault(builder.AddProject<Projects.Andor_Chat_Service>("chat-api"), "chat")
    .WithHttpHealthCheck("/health")
    .WithReference(accountsApi)
    .WaitFor(accountsApi);

var onboardingApi = WithVault(builder.AddProject<Projects.Andor_Onboarding_Service>("onboarding-api"), "onboarding")
    .WithHttpHealthCheck("/health")
    // Verify calls Users.Service synchronously (POST /v1/users) and gets its client-credentials
    // token from Identity.Service — both are now hard dependencies of signup verification, not just
    // choreographed reactions to it. Communications.Service is a softer dependency (notification
    // requests), referenced here too since Onboarding now calls its HTTP endpoint instead of
    // publishing to the queue directly.
    .WithReference(userServiceApi)
    .WithReference(userIdentityApi)
    .WithReference(communicationsApi)
    // Sign-up from an invite link checks the link token with Accounts' anonymous invite preview (Epic #278).
    .WithReference(accountsApi)
    .WaitFor(userServiceApi)
    .WaitFor(userIdentityApi)
    .WaitFor(communicationsApi);

// The vault has no gateway route on purpose: it must be reachable before Identity and the gateway start.
var reverseProxy = builder.AddProject<Projects.Andor_Admin_ReverseProxy_Yarp>("reverse-proxy", launchProfileName: "https")
    .WithEndpoint("https", endpoint =>
    {
        endpoint.Port = 7000;
        endpoint.IsProxied = false;
    })
    .WithReference(userIdentityApi)
    .WithReference(userServiceApi)
    .WithReference(assetsApi)
    .WithReference(goalsApi)
    .WithReference(tasksApi)
    .WithReference(accountsApi)
    .WithReference(communicationsApi)
    .WithReference(onboardingApi)
    .WithReference(subscriptionsApi)
    .WithReference(chatApi)
    .WaitFor(userIdentityApi)
    .WaitFor(userServiceApi)
    .WaitFor(assetsApi)
    .WaitFor(goalsApi)
    .WaitFor(tasksApi)
    .WaitFor(accountsApi)
    .WaitFor(communicationsApi)
    .WaitFor(onboardingApi)
    .WaitFor(subscriptionsApi)
    .WaitFor(chatApi);

// Admin console (Blazor). Signs in through Identity.Service (OIDC authorization code + PKCE) and calls
// its users/client-application admin APIs with the resulting access token.
WithVault(builder.AddProject<Projects.Andor_Admin_Web>("admin-web", launchProfileName: "https"), "admin-web")
    .WithEnvironment("Authentication__Authority", userIdentityApi.GetEndpoint("https"))
    .WithReference(userIdentityApi)
    // Templates/drafts/test sends go through the gateway's /communications route; plans through /subscriptions.
    .WithReference(reverseProxy)
    // Vault management (secrets, access, service tokens) is called directly on the vault's HTTPS endpoint.
    .WithReference(configVault)
    .WaitFor(userIdentityApi)
    .WaitFor(reverseProxy);

// Links in e-mails (<app_url> in the templates) point to the local web app.
builder.AddAzureFunctionsProject<Projects.Andor_Communications_External>("andor-communications-external")
    .WithEnvironment("App__PublicUrl", "http://localhost:3000");

// Test-only endpoints for the e2e suite (`v1/test-support`, see TestSupportAttribute): on for local runs only, never in a
// published deployment. The services also refuse them in the Production environment.
if (!builder.ExecutionContext.IsPublishMode)
{
    userIdentityApi.WithEnvironment("TestSupport__Enabled", "true");
    onboardingApi.WithEnvironment("TestSupport__Enabled", "true");
    subscriptionsApi.WithEnvironment("TestSupport__Enabled", "true");
    // Lifts the reverse proxy's per-client limits of the invite endpoints, which the e2e suite calls many times.
    reverseProxy.WithEnvironment("TestSupport__Enabled", "true");
}

// Optional external OpenTelemetry backend (for example a local grafana/otel-lgtm container). When
// Telemetry:OtlpEndpoint is set (AppHost User Secrets), every service exports logs, metrics and traces there
// instead of the Aspire dashboard; the dashboard keeps resources and console logs. OTEL_SERVICE_NAME stays the
// Aspire resource name, so services show up in Grafana with the same names.
var otlpEndpoint = builder.Configuration["Telemetry:OtlpEndpoint"];
if (!string.IsNullOrWhiteSpace(otlpEndpoint))
{
    var otlpProtocol = builder.Configuration["Telemetry:OtlpProtocol"] ?? "grpc";
    foreach (var project in builder.Resources.OfType<ProjectResource>().ToList())
    {
        builder.CreateResourceBuilder(project).WithEnvironment(context =>
        {
            context.EnvironmentVariables["OTEL_EXPORTER_OTLP_ENDPOINT"] = otlpEndpoint;
            context.EnvironmentVariables["OTEL_EXPORTER_OTLP_PROTOCOL"] = otlpProtocol;
            // The dashboard's API-key header means nothing to the external collector.
            context.EnvironmentVariables.Remove("OTEL_EXPORTER_OTLP_HEADERS");
        });
    }
}

await builder.Build().RunAsync();
