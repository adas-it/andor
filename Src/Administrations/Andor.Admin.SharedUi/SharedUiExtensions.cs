using BlazorBlueprint.Components;
using Andor.Admin.SharedUi.Localization;
using Andor.Admin.SharedUi.SignIn;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Admin.SharedUi;

public static class SharedUiExtensions
{
    public static IServiceCollection AddSharedUi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddBlazorBlueprintComponents();
        services.AddLocalization();
        services.AddScoped<SignInText>();
        services.AddOptions<SignInOptions>()
            .BindConfiguration(SignInOptions.SectionName)
            .Validate(options => !string.IsNullOrWhiteSpace(options.ServerName), "SignIn:ServerName is required.")
            .Validate(options => options.IdentityProviders.All(provider => !string.IsNullOrWhiteSpace(provider)),
                "SignIn:IdentityProviders must contain non-empty display names.")
            .ValidateOnStart();
        return services;
    }
}
