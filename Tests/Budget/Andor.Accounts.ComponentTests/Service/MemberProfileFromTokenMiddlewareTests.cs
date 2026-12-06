using System.Net;
using System.Security.Claims;
using Andor.Accounts.Domain.Members;
using Andor.Accounts.Service;
using Andor.Authorizations.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Andor.Accounts.ComponentTests.Service;

public class MemberProfileFromTokenMiddlewareTests
{
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Mock<IMemberProfileRepository> _profiles = new();
    private readonly Mock<ICurrentUserService> _currentUser = new();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private HttpStatusCode _usersStatus = HttpStatusCode.NotFound;
    private string _usersBody = "{}";
    private int _nextCalls;

    private sealed class UsersStub(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond());
    }

    public MemberProfileFromTokenMiddlewareTests()
    {
        _ = _currentUser.Setup(c => c.GetCurrentUser()).Returns(() => new ApplicationUser(_userId, "Users", true, "TenantA"));
        _ = _profiles.Setup(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, MemberProfile>());
    }

    private async Task InvokeAsync(string? bearer = "token", params Claim[] claims)
    {
        var users = new UsersDirectory(
            new HttpClient(new UsersStub(() => new HttpResponseMessage(_usersStatus) { Content = new StringContent(_usersBody) }))
            { BaseAddress = new Uri("http://users.test/") },
            NullLogger<UsersDirectory>.Instance);
        var services = new ServiceCollection()
            .AddSingleton(_profiles.Object)
            .AddSingleton(users)
            .BuildServiceProvider();
        var context = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")),
        };
        if (bearer is not null)
        {
            context.Request.Headers.Authorization = $"Bearer {bearer}";
        }

        var middleware = new MemberProfileFromTokenMiddleware(_ => { _nextCalls++; return Task.CompletedTask; }, _cache,
            NullLogger<MemberProfileFromTokenMiddleware>.Instance);
        await middleware.InvokeAsync(context, _currentUser.Object);
    }

    [Fact]
    public async Task AMemberWithoutAProfile_GetsTheNameFromUsers()
    {
        _usersStatus = HttpStatusCode.OK;
        _usersBody = """{"data":{"firstName":"Ana","lastName":"Silva"}}""";

        await InvokeAsync();

        _profiles.Verify(p => p.UpsertAsync(_userId, "Ana", "Silva", It.IsAny<CancellationToken>()), Times.Once());
        Assert.Equal(1, _nextCalls);
    }

    [Fact]
    public async Task AMemberWhoseProfileIsStillTheUnknownPlaceholder_IsRenamed()
    {
        var placeholder = MemberProfile.From(_userId, null, null);
        _ = _profiles.Setup(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, MemberProfile> { [_userId] = placeholder });
        _usersStatus = HttpStatusCode.OK;
        _usersBody = """{"data":{"firstName":"Caio","lastName":null}}""";

        await InvokeAsync();

        _profiles.Verify(p => p.UpsertAsync(_userId, "Caio", null, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task AMemberWhoAlreadyHasARealName_IsLeftAlone()
    {
        _ = _profiles.Setup(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, MemberProfile> { [_userId] = MemberProfile.From(_userId, "Ana", "Silva") });

        await InvokeAsync();

        _profiles.Verify(p => p.UpsertAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never());
        Assert.Equal(1, _nextCalls);
    }

    [Fact]
    public async Task WhenUsersCannotTell_TheNameClaimOfTheTokenIsUsed()
    {
        await InvokeAsync("token", new Claim("name", "Dora Lima"));

        _profiles.Verify(p => p.UpsertAsync(_userId, "Dora Lima", null, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Theory]
    [InlineData("dora@example.com", null)]
    [InlineData("doralima", "DoraLima")]
    [InlineData("  ", null)]
    public async Task ANameClaimThatIsAnEmailOrTheUserName_IsNotShownAsTheMemberName(string name, string? preferredUserName)
    {
        var claims = preferredUserName is null
            ? new[] { new Claim("name", name) }
            : [new Claim("name", name), new Claim("preferred_username", preferredUserName)];

        await InvokeAsync("token", claims);

        _profiles.Verify(p => p.UpsertAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never());
        Assert.Equal(1, _nextCalls);
    }

    [Fact]
    public async Task WithoutABearerToken_OnlyTheTokenClaimIsAvailable()
    {
        await InvokeAsync(bearer: null, new Claim(ClaimTypes.Name, "Eva Costa"));

        _profiles.Verify(p => p.UpsertAsync(_userId, "Eva Costa", null, It.IsAny<CancellationToken>()), Times.Once());
    }

    [Fact]
    public async Task TheCheckRunsOncePerUserWithinTheCacheWindow()
    {
        await InvokeAsync("token", new Claim("name", "Dora Lima"));
        await InvokeAsync("token", new Claim("name", "Dora Lima"));

        _profiles.Verify(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Once());
        Assert.Equal(2, _nextCalls);
    }

    [Fact]
    public async Task AnAnonymousCaller_IsNotChecked()
    {
        _ = _currentUser.Setup(c => c.GetCurrentUser()).Returns(new ApplicationUser(Guid.Empty, "Anonymous", false, "TenantA"));

        await InvokeAsync();

        _profiles.Verify(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never());
        Assert.Equal(1, _nextCalls);
    }

    [Fact]
    public async Task AFailureWhileHealing_NeverFailsTheRequest()
    {
        _ = _profiles.Setup(p => p.GetManyAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));

        await InvokeAsync();

        Assert.Equal(1, _nextCalls);
    }
}
