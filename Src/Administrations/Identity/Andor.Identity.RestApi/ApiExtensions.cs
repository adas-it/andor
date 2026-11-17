using Andor.Identity.RestApi.Controllers;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Identity.RestApi;

public static class ApiExtensions
{
    public static IMvcBuilder UseApi(this IMvcBuilder mvc)
    {
        mvc.PartManager.ApplicationParts.Add(new AssemblyPart(typeof(UsersAdministrationController).Assembly));

        return mvc;
    }
}