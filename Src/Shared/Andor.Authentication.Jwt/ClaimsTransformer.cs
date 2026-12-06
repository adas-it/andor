using Microsoft.AspNetCore.Authentication;
using System.Security.Claims;

namespace Andor.Authentication.Jwt;

public class ClaimsTransformer : IClaimsTransformation
{
    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        var claimsIdentity = principal.Identity as ClaimsIdentity
            ?? throw new InvalidOperationException("The principal has no claims identity.");

        if (claimsIdentity.IsAuthenticated && claimsIdentity.HasClaim((claim) => claim.Type == "realm_access"))
        {
            var userRole = claimsIdentity.FindFirst((claim) => claim.Type == "realm_access")
                ?? throw new InvalidOperationException("The realm_access claim is missing.");

            var content = Newtonsoft.Json.Linq.JObject.Parse(userRole.Value);

            foreach (var role in content["roles"] ?? throw new InvalidOperationException("The realm_access claim has no roles."))
            {
                claimsIdentity.AddClaim(new Claim(ClaimTypes.Role, role.ToString()));
            }
        }

        return Task.FromResult(principal);
    }
}
