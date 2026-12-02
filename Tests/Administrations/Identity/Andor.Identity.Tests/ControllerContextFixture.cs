using Moq;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;

namespace Andor.Identity.Tests;

/// <summary>An HTTP context with a faked authentication service, for calling the sign-in controllers directly.</summary>
public static class ControllerContextFixture
{
    public static Mock<IAuthenticationService> Attach(ControllerBase controller, OpenIddictRequest? request = null)
    {
        var authentication = new Mock<IAuthenticationService>();
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(authentication.Object).BuildServiceProvider(),
        };
        if (request is not null)
        {
            context.Features.Set(new OpenIddictServerAspNetCoreFeature
            {
                Transaction = new OpenIddictServerTransaction { Request = request },
            });
        }

        controller.ControllerContext = new ControllerContext { HttpContext = context };
        if (controller is Controller withViews)
        {
            withViews.TempData = new TempDataDictionary(context, Mock.Of<ITempDataProvider>());
        }

        var url = new Mock<IUrlHelper>();
        url.Setup(u => u.IsLocalUrl(It.IsAny<string?>())).Returns((string? value) => value?.StartsWith('/') == true);
        url.Setup(u => u.Content(It.IsAny<string?>())).Returns("/");
        url.Setup(u => u.Action(It.IsAny<UrlActionContext>())).Returns("/");
        controller.Url = url.Object;

        return authentication;
    }

    public static void SessionIs(Mock<IAuthenticationService> authentication, ClaimsPrincipal principal)
        => authentication
            .Setup(a => a.AuthenticateAsync(It.IsAny<HttpContext>(), It.IsAny<string?>()))
            .ReturnsAsync(AuthenticateResult.Success(new AuthenticationTicket(principal, "test")));
}
