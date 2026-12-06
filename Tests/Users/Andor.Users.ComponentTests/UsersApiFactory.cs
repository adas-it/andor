using Andor.ComponentTests.Common;
using Andor.Users.Infrastructure.Context;

namespace Andor.Users.ComponentTests;

public sealed class UsersApiFactory : ComponentTestWebApplicationFactory<Program, UserContext>
{
}
