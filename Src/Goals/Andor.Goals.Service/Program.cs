using Andor.Authentication.Jwt;
using Andor.Authorizations.Application;
using Andor.ConfigVault.Client;
using Andor.Documentation.Swagger;
using Andor.Goals.Binder;
using Andor.ServiceDefaults;
using Asp.Versioning.ApiExplorer;

var builder = WebApplication.CreateBuilder(args);

await builder.Configuration.AddConfigVaultAsync();

builder.AddServiceDefaults();

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.AddSwagger();

builder.Services.ConfigureJwt(builder.Configuration);

builder.UseGoals(builder.Configuration);

builder.Services.UseAuthorizations();

var app = builder.Build();

app.UseExceptionHandler();

app.UseCustomSwagger(app.Services.GetRequiredService<IApiVersionDescriptionProvider>(), app.Configuration);

app.UseHttpsRedirection();

app.MapDefaultEndpoints();

app.UseAuthentication();

app.UseAuthorization();

app.MapControllers();

await app.ApplyGoalsMigrationsAsync();

await app.RunAsync();

public partial class Program
{
    protected Program()
    {
    }
}
