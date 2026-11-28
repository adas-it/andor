using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Andor.Identity.Tests;

public sealed class ExternalProviderDiagnosticsTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Theory]
    [InlineData("")]
    [InlineData("http://login.example.com/")]
    [InlineData("https://169.254.169.254/")]
    [InlineData("https://login.microsoftonline.com/common/v2.0")]
    public async Task An_invalid_authority_is_refused_without_a_network_call(string authority)
    {
        var services = new ServiceCollection();
        _ = services.AddHttpClient(ExternalProviderDiagnostics.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => throw new InvalidOperationException("No request may be sent."));
        await using var provider = services.BuildServiceProvider();
        var diagnostics = new ExternalProviderDiagnostics(provider.GetRequiredService<IHttpClientFactory>());

        var result = await diagnostics.TestConnectionAsync(authority, Ct);

        result.Success.Should().BeFalse();
        result.FailureCode.Should().Be(ExternalProviderDiagnostics.InvalidAuthority);
    }

    [Fact]
    public async Task The_mapping_preview_lists_every_rule_and_grants_the_matching_groups()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;
        await using var db = new AppDbContext(options);
        db.ExternalGroupMappings.AddRange(
            new ExternalGroupMapping { Id = Guid.NewGuid(), Provider = "entra", ExternalGroup = "ops", AndorGroup = "Operators", Priority = 20 },
            new ExternalGroupMapping { Id = Guid.NewGuid(), Provider = "entra", ExternalGroup = "admins", AndorGroup = "Admin", Priority = 10 },
            new ExternalGroupMapping { Id = Guid.NewGuid(), Provider = "other", ExternalGroup = "ops", AndorGroup = "Elsewhere", Priority = 1 });
        await db.SaveChangesAsync(Ct);
        var service = new ExternalSignInService(db, TimeProvider.System);

        var granted = await service.PreviewMappingAsync("entra", ["ops", "admins", "unrelated"], Ct);
        var denied = await service.PreviewMappingAsync("entra", ["unrelated"], Ct);

        granted.Granted.Should().BeTrue();
        granted.PrimaryGroup.Should().Be("Admin");
        granted.Groups.Should().BeEquivalentTo("Admin", "Operators");
        granted.Trace.Select(step => step.ExternalGroup).Should().Equal("admins", "ops");
        granted.Trace.Should().OnlyContain(step => step.Matched);
        denied.Granted.Should().BeFalse();
        denied.PrimaryGroup.Should().BeNull();
        denied.Trace.Should().HaveCount(2).And.OnlyContain(step => !step.Matched);
    }
}
