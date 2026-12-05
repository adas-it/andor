using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Andor.Foundation.Api;

/// <summary>
/// Marks the test-only endpoints used by the e2e suite to seed and clean its data (route <c>v1/test-support</c>).
/// They answer 404, as if they did not exist, unless <c>TestSupport:Enabled</c> is <c>true</c> and the environment is not
/// Production. The AppHost turns the setting on for local runs only. The endpoints only act on <see cref="EmailDomain"/>
/// e-mails, so real users are never touched.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class TestSupportAttribute : Attribute, IResourceFilter
{
    public const string SettingKey = "TestSupport:Enabled";

    /// <summary>The reserved test domain (RFC 2606) of every e2e user.</summary>
    public const string EmailDomain = "@familybudget.test";

    public static bool IsEnabled(IConfiguration configuration, IHostEnvironment environment)
        => !environment.IsProduction() && configuration.GetValue<bool>(SettingKey);

    public static bool IsTestEmail(string? email)
        => !string.IsNullOrWhiteSpace(email)
           && email.Trim().EndsWith(EmailDomain, StringComparison.OrdinalIgnoreCase)
           && email.Trim().Length > EmailDomain.Length;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var services = context.HttpContext.RequestServices;
        if (!IsEnabled(services.GetRequiredService<IConfiguration>(), services.GetRequiredService<IHostEnvironment>()))
        {
            context.Result = new NotFoundResult();
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
