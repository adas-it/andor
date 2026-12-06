using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Andor.Documentation.Swagger;

public record IdentityProvider
{
    public string Authority { get; set; } = string.Empty;
    public string[] Scopes { get; set; } = [];
    public string SwaggerClientId { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
}
