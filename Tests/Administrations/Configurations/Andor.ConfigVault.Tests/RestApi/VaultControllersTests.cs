using System.Security.Claims;
using Andor.ConfigVault.Application;
using Andor.ConfigVault.Contracts;
using Andor.ConfigVault.Domain;
using Andor.ConfigVault.RestApi;
using Andor.Foundation.Contracts.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Andor.ConfigVault.Tests.RestApi;

public class VaultControllersTests
{
    private readonly Mock<IVaultManagementService> _management = new();
    private readonly Mock<IVaultBootstrapService> _bootstrap = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static VaultManagementView View() => new(Guid.NewGuid(), [], [], []);

    private static ApplicationResult<VaultManagementView> Failure(ErrorModel error) => VaultErrors.Fail<VaultManagementView>(error);

    private VaultManagementController Management(params Claim[] claims)
        => new(_management.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) },
            },
        };

    private static int StatusOf(IActionResult result) => result.Should().BeAssignableTo<IStatusCodeActionResult>().Subject.StatusCode!.Value;

    [Fact]
    public async Task Bootstrap_ShouldLoadTheValuesOfTheCredentialInTheToken()
    {
        var credentialId = Guid.NewGuid();
        _bootstrap.Setup(b => b.BootstrapAsync(VaultCredentialId.Load(credentialId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VaultBootstrapResponse { Values = new Dictionary<string, string> { ["Some:Key"] = "test-secret-value" } });
        var controller = new VaultController(_bootstrap.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, credentialId.ToString())], "test")),
                },
            },
        };

        var result = await controller.BootstrapAsync(Ct);

        StatusOf(result).Should().Be(StatusCodes.Status200OK);
        var response = result.Should().BeOfType<OkObjectResult>().Subject.Value.Should().BeOfType<DefaultResponse<VaultBootstrapResponse>>().Subject;
        response.Data!.Values.Should().ContainKey("Some:Key");
    }

    [Fact]
    public async Task Bootstrap_WhenTheVaultDenies_ShouldAnswerForbidden()
    {
        _bootstrap.Setup(b => b.BootstrapAsync(It.IsAny<VaultCredentialId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(VaultErrors.Fail<VaultBootstrapResponse>(VaultErrors.Forbidden()));
        var controller = new VaultController(_bootstrap.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "test")),
                },
            },
        };

        var result = await controller.BootstrapAsync(Ct);

        StatusOf(result).Should().Be(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task Read_ShouldReturnTheManagementView()
    {
        var view = View();
        _management.Setup(m => m.ReadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(view);

        var result = await Management().ReadAsync(Ct);

        result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<DefaultResponse<VaultManagementView>>()
            .Which.Data.Should().BeSameAs(view);
    }

    [Fact]
    public async Task Read_WhenTheServiceReturnsNothing_ShouldAnswerNoContent()
    {
        _management.Setup(m => m.ReadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(ApplicationResult<VaultManagementView>.Success());

        var result = await Management().ReadAsync(Ct);

        StatusOf(result).Should().Be(StatusCodes.Status204NoContent);
    }

    [Theory]
    [MemberData(nameof(ErrorStatuses))]
    public async Task Failures_ShouldMapToTheVaultStatusAndKeepTheErrors(ErrorModel error, int expectedStatus)
    {
        _management.Setup(m => m.ReadAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Failure(error));

        var result = await Management().ReadAsync(Ct);

        StatusOf(result).Should().Be(expectedStatus);
        var response = result.Should().BeOfType<ObjectResult>().Subject.Value.Should().BeOfType<DefaultResponse<object>>().Subject;
        response.Errors.Should().ContainSingle(e => e.Code == error.Code);
    }

    public static TheoryData<ErrorModel, int> ErrorStatuses() => new()
    {
        { VaultErrors.Forbidden(), StatusCodes.Status403Forbidden },
        { VaultErrors.NotFound("test missing"), StatusCodes.Status404NotFound },
        { VaultErrors.Conflict(), StatusCodes.Status409Conflict },
        { VaultErrors.Invalid("test invalid"), StatusCodes.Status400BadRequest },
    };

    [Fact]
    public async Task SetValue_ShouldPassTheRequestAndTheSignedInAdministrator()
    {
        VaultActor? actor = null;
        var request = new SetVaultSecretValueRequest { Revision = Guid.NewGuid(), Value = "test-secret-value" };
        _management.Setup(m => m.SetValueAsync("users-database", request, It.IsAny<VaultActor>(), It.IsAny<CancellationToken>()))
            .Callback<string, SetVaultSecretValueRequest, VaultActor, CancellationToken>((_, _, a, _) => actor = a)
            .ReturnsAsync(View());

        var result = await Management(new Claim("sub", "admin-1"), new Claim("name", "Test Admin"))
            .SetValueAsync("users-database", request, Ct);

        StatusOf(result).Should().Be(StatusCodes.Status200OK);
        actor.Should().Be(new VaultActor("admin-1", "Test Admin", VaultActor.User));
    }

    [Fact]
    public async Task SetAccess_ShouldPassTheRequestAndAnswerConflictWhenTheRevisionIsStale()
    {
        var request = new SetVaultSecretAccessRequest { Revision = Guid.NewGuid() };
        _management.Setup(m => m.SetAccessAsync("users-database", request, It.IsAny<VaultActor>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Failure(VaultErrors.Conflict()));

        var result = await Management().SetAccessAsync("users-database", request, Ct);

        StatusOf(result).Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    public async Task IssueToken_ShouldReturnTheTokenOnce()
    {
        var request = new IssueServiceTokenRequest { ExpiresAt = VaultFixture.Now.AddDays(30) };
        var issued = new VaultCredentialIssuedResponse(Guid.NewGuid(), "users", "cv1.test-token", VaultFixture.Now.AddDays(30));
        _management.Setup(m => m.IssueTokenAsync("users", request, It.IsAny<VaultActor>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(issued);

        var result = await Management().IssueTokenAsync("users", request, Ct);

        result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeOfType<DefaultResponse<VaultCredentialIssuedResponse>>()
            .Which.Data.Should().Be(issued);
    }

    [Fact]
    public async Task RevokeToken_ShouldRevokeTheGivenCredentialAsTheSignedInAdministrator()
    {
        var credentialId = Guid.NewGuid();
        _management.Setup(m => m.RevokeTokenAsync(credentialId, It.IsAny<VaultActor>(), It.IsAny<CancellationToken>())).ReturnsAsync(View());

        var result = await Management(new Claim(ClaimTypes.NameIdentifier, "admin-2")).RevokeTokenAsync(credentialId, Ct);

        StatusOf(result).Should().Be(StatusCodes.Status200OK);
        _management.Verify(m => m.RevokeTokenAsync(credentialId,
            It.Is<VaultActor>(a => a.Id == "admin-2" && a.Name == "admin-2"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CurrentUser_WithoutAnyClaim_ShouldBeUnknown()
    {
        _management.Setup(m => m.RevokeTokenAsync(It.IsAny<Guid>(), It.IsAny<VaultActor>(), It.IsAny<CancellationToken>())).ReturnsAsync(View());

        await Management().RevokeTokenAsync(Guid.NewGuid(), Ct);

        _management.Verify(m => m.RevokeTokenAsync(It.IsAny<Guid>(),
            It.Is<VaultActor>(a => a.Id == "unknown" && a.Name == "unknown" && a.Type == VaultActor.User), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("preferred_username", "test.user")]
    [InlineData("email", "test.user@example.invalid")]
    public async Task CurrentUser_ShouldFallBackThroughTheNameClaims(string claimType, string expectedName)
    {
        _management.Setup(m => m.RevokeTokenAsync(It.IsAny<Guid>(), It.IsAny<VaultActor>(), It.IsAny<CancellationToken>())).ReturnsAsync(View());

        await Management(new Claim("sub", "admin-3"), new Claim(claimType, expectedName)).RevokeTokenAsync(Guid.NewGuid(), Ct);

        _management.Verify(m => m.RevokeTokenAsync(It.IsAny<Guid>(),
            It.Is<VaultActor>(a => a.Id == "admin-3" && a.Name == expectedName), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CurrentUser_ShouldDropControlCharactersAndLimitTheLengthOfClaims()
    {
        _management.Setup(m => m.RevokeTokenAsync(It.IsAny<Guid>(), It.IsAny<VaultActor>(), It.IsAny<CancellationToken>())).ReturnsAsync(View());
        var longName = new string('n', 300);

        await Management(new Claim("sub", "admin\r\n-4"), new Claim("name", longName)).RevokeTokenAsync(Guid.NewGuid(), Ct);

        _management.Verify(m => m.RevokeTokenAsync(It.IsAny<Guid>(),
            It.Is<VaultActor>(a => a.Id == "admin-4" && a.Name.Length == 256), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task VaultResult_WithoutAResult_ShouldThrow()
    {
        _management.Setup(m => m.ReadAsync(It.IsAny<CancellationToken>())).ReturnsAsync((ApplicationResult<VaultManagementView>)null!);

        var act = () => Management().ReadAsync(Ct);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public void UseConfigVaultApi_ShouldAddTheVaultControllersAssemblyAsAnApplicationPart()
    {
        var services = new ServiceCollection();

        var returned = services.UseConfigVaultApi();

        returned.Should().BeSameAs(services);
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ApplicationPartManager>().ApplicationParts
            .OfType<AssemblyPart>()
            .Should().Contain(part => part.Assembly == typeof(VaultController).Assembly);
    }
}
