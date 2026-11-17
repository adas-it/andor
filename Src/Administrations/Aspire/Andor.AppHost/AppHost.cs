var builder = DistributedApplication.CreateBuilder(args);

var configurationsApi = builder.AddProject<Projects.Andor_Configurations_Service>("configurations-service")
    .WithHttpHealthCheck("/health");

var userIdentityApi = builder.AddProject<Projects.Andor_Identity_Service>("user-identity");

var userServiceApi = builder.AddProject<Projects.Andor_Users_Service>("user-service")
    .WithHttpHealthCheck("/health");

var assetsApi = builder.AddProject<Projects.Andor_Assets_Service>("assets-service")
    .WithHttpHealthCheck("/health");

var accountsApi = builder.AddProject<Projects.Andor_Accounts_Service>("accounts-api")
    .WithHttpHealthCheck("/health");

var communicationsApi = builder.AddProject<Projects.Andor_Communications_Service>("communications-api")
    .WithHttpHealthCheck("/health");

var onboardingApi = builder.AddProject<Projects.Andor_Onboarding_Service>("onboarding-api")
    .WithHttpHealthCheck("/health")
    // Verify calls Users.Service synchronously (POST /v1/users) and gets its client-credentials
    // token from Identity.Service — both are now hard dependencies of signup verification, not just
    // choreographed reactions to it. Communications.Service is a softer dependency (notification
    // requests), referenced here too since Onboarding now calls its HTTP endpoint instead of
    // publishing to the queue directly.
    .WithReference(userServiceApi)
    .WithReference(userIdentityApi)
    .WithReference(communicationsApi)
    .WaitFor(userServiceApi)
    .WaitFor(userIdentityApi)
    .WaitFor(communicationsApi);

builder.AddProject<Projects.Andor_Admin_ReverseProxy_Yarp>("reverse-proxy", launchProfileName: "https")
    .WithEndpoint("https", endpoint =>
    {
        endpoint.Port = 7000;
        endpoint.IsProxied = false;
    })
    .WithReference(configurationsApi)
    .WithReference(userIdentityApi)
    .WithReference(userServiceApi)
    .WithReference(assetsApi)
    .WithReference(accountsApi)
    .WithReference(communicationsApi)
    .WithReference(onboardingApi)
    .WaitFor(configurationsApi)
    .WaitFor(userIdentityApi)
    .WaitFor(userServiceApi)
    .WaitFor(assetsApi)
    .WaitFor(accountsApi)
    .WaitFor(communicationsApi)
    .WaitFor(onboardingApi);

// Admin console (Blazor). Signs in through Identity.Service (OIDC authorization code + PKCE) and calls
// its users/client-application admin APIs with the resulting access token.
builder.AddProject<Projects.Andor_Admin_Web>("admin-web", launchProfileName: "https")
    .WithEnvironment("Authentication__Authority", userIdentityApi.GetEndpoint("https"))
    .WithReference(userIdentityApi)
    .WaitFor(userIdentityApi);

builder.AddProject<Projects.Andor_Goals_Service>("goals-service")
    .WithHttpHealthCheck("/health");

builder.AddAzureFunctionsProject<Projects.Andor_Communications_External>("andor-communications-external");

builder.Build().Run();
