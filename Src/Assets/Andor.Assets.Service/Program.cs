using Andor.ServiceDefaults;

// Placeholder service (hello world). The previous implementation is in git history.
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

var app = builder.Build();

app.MapDefaultEndpoints();

app.MapGet("/", () => Results.Ok(new { service = "assets", status = "ok" }));

await app.RunAsync();
