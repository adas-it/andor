using Andor.ConfigVault.Binder;
using Andor.ConfigVault.Infrastructure;
using Andor.ServiceDefaults;
using Microsoft.AspNetCore.DataProtection;

// Operator commands (run with the same account, configuration and key-ring access as the service):
//   --vault-migrate    apply EF migrations and exit
//   --vault-provision  first installation from ConfigVault:ProvisioningFile; prints one token per service, once
//   --vault-set-secret <name>               sets a catalog secret from standard input
//   --vault-copy-secret <source> <target>   copies a secret's value (e.g. a shared database) without showing it
//   --vault-issue-token <service> [days]    issues a reader token and writes only the token to standard output
string[] commands = ["--vault-migrate", "--vault-provision"];
string[] operatorCommands = ["--vault-set-secret", "--vault-copy-secret", "--vault-issue-token"];
if (args.Count(commands.Concat(operatorCommands).Contains) > 1)
    throw new ArgumentException("Run one vault command at a time.");

// Operator commands take positional arguments; keep them away from the host's configuration parser.
var operatorIndex = Array.FindIndex(args, operatorCommands.Contains);
var operatorArgs = operatorIndex < 0 ? [] : args[operatorIndex..];
var hostArgs = operatorIndex < 0 ? args : args[..operatorIndex];

var builder = WebApplication.CreateBuilder(hostArgs.Where(a => !commands.Contains(a)).ToArray());

builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.UseConfigVault();

var app = builder.Build();

// Fail before listening when the certificate / key ring cannot encrypt and decrypt.
var probe = app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Andor.ConfigVault.Startup");
if (probe.Unprotect(probe.Protect("startup")) != "startup")
    throw new InvalidOperationException("ConfigVault encryption validation failed.");

// Like every other service, the vault brings its schema up to date before it serves or runs its Outbox.
await app.Services.MigrateConfigVaultAsync();

if (args.Contains("--vault-migrate", StringComparer.Ordinal))
    return;

if (operatorArgs.Length > 0)
{
    await app.Services.RunVaultOperatorCommandAsync(operatorArgs, Console.In, Console.Out);
    return;
}

if (args.Contains("--vault-provision", StringComparer.Ordinal))
{
    var file = app.Configuration["ConfigVault:ProvisioningFile"]
        ?? throw new InvalidOperationException("ConfigVault:ProvisioningFile must point to the protected installer JSON file.");
    await app.Services.ProvisionConfigVaultAsync(Path.GetFullPath(file, app.Environment.ContentRootPath), Console.Out);
    return;
}

// Certificates the vault owns are created here, so their private keys are never handled by a person.
await app.Services.GenerateMissingCertificatesAsync();

app.UseExceptionHandler();
app.UseHttpsRedirection();
app.MapDefaultEndpoints();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

await app.RunAsync();

/// <summary>Entry point; public for WebApplicationFactory-based tests.</summary>
public partial class Program
{
    protected Program()
    {
    }
}
