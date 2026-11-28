using Andor.Identity.Application;
using Andor.Identity.Domain;
using Andor.Identity.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Andor.Identity.Tests;

public sealed class ExternalProviderStoreTests : IAsyncDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private const string Secret = "s3cret-value-123";

    private readonly ServiceProvider services;

    public ExternalProviderStoreTests()
    {
        var name = Guid.NewGuid().ToString("N");
        var configuration = new ConfigurationBuilder().Build();
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddDataProtection().UseEphemeralDataProtectionProvider();
        collection.AddSingleton<IConfiguration>(configuration);
        collection.AddSingleton(TimeProvider.System);
        collection.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(name));
        collection.AddScoped<IIdentityDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        _ = collection.AddAuthentication().AddExternalProviders();
        services = collection.BuildServiceProvider();
    }

    public async ValueTask DisposeAsync() => await services.DisposeAsync();

    private static ExternalProviderInput Valid(string key = "entra", string? secret = Secret)
        => new(key, "Microsoft Entra ID", "https://login.microsoftonline.com/11111111-1111-1111-1111-111111111111/v2.0", "client-id", secret, null);

    [Fact]
    public async Task Creating_a_provider_stores_the_secret_protected_and_adds_a_disabled_scheme()
    {
        await using var scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ExternalProviderStore>();

        var result = await store.CreateAsync(Valid(), Ct);

        result.Succeeded.Should().BeTrue(string.Join(",", result.Errors));
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.ExternalProviderDefinitions.SingleAsync(Ct);
        row.ProtectedClientSecret.Should().NotBeNullOrWhiteSpace().And.NotContain(Secret);
        row.GroupClaim.Should().Be("groups");
        (await services.GetRequiredService<IAuthenticationSchemeProvider>().GetSchemeAsync("External.entra")).Should().NotBeNull();
        services.GetRequiredService<ExternalProviderRegistry>().Find("entra")!.ClientSecret.Should().Be(Secret);
        var listed = (await store.ListAsync(Ct)).Single();
        listed.Enabled.Should().BeFalse();
    }

    [Fact]
    public async Task The_options_of_a_database_provider_come_from_the_registry()
    {
        await using var scope = services.CreateAsyncScope();
        _ = await scope.ServiceProvider.GetRequiredService<ExternalProviderStore>().CreateAsync(Valid(), Ct);

        var options = services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get("External.entra");

        options.ClientId.Should().Be("client-id");
        options.ClientSecret.Should().Be(Secret);
        options.CallbackPath.ToString().Should().Be("/signin-external/entra");
        options.UsePkce.Should().BeTrue();
    }

    [Theory]
    [InlineData("bad key!", "https://idp.example.test", "client", Secret, AccountErrors.InvalidProviderKey)]
    [InlineData("ok", "http://idp.example.test", "client", Secret, AccountErrors.InvalidProviderAuthority)]
    [InlineData("ok", "https://login.microsoftonline.com/common/v2.0", "client", Secret, AccountErrors.InvalidProviderAuthority)]
    [InlineData("ok", "https://169.254.169.254/latest", "client", Secret, AccountErrors.InvalidProviderAuthority)]
    [InlineData("ok", "https://idp.example.test", "", Secret, AccountErrors.InvalidProviderField)]
    [InlineData("ok", "https://idp.example.test", "client", "", AccountErrors.ProviderSecretRequired)]
    public async Task Invalid_providers_are_rejected_with_a_specific_error(
        string key, string authority, string clientId, string secret, string expected)
    {
        await using var scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ExternalProviderStore>();

        var result = await store.CreateAsync(new ExternalProviderInput(key, "Name", authority, clientId, secret, null), Ct);

        result.Outcome.Should().Be(AccountOutcome.Invalid);
        result.Errors.Should().Contain(expected);
        (await scope.ServiceProvider.GetRequiredService<AppDbContext>().ExternalProviderDefinitions.AnyAsync(Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task A_duplicate_key_is_a_conflict()
    {
        await using var scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ExternalProviderStore>();
        _ = await store.CreateAsync(Valid(), Ct);

        var result = await store.CreateAsync(Valid(), Ct);

        result.Outcome.Should().Be(AccountOutcome.Conflict);
        result.Errors.Should().Contain(AccountErrors.ProviderKeyTaken);
    }

    [Fact]
    public async Task Updating_with_a_blank_secret_keeps_the_stored_secret()
    {
        await using var scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ExternalProviderStore>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _ = await store.CreateAsync(Valid(), Ct);
        var before = (await db.ExternalProviderDefinitions.AsNoTracking().SingleAsync(Ct)).ProtectedClientSecret;

        var result = await store.UpdateAsync("entra", Valid(secret: "  ") with { Name = "Renamed" }, Ct);

        result.Succeeded.Should().BeTrue(string.Join(",", result.Errors));
        var row = await db.ExternalProviderDefinitions.AsNoTracking().SingleAsync(Ct);
        row.Name.Should().Be("Renamed");
        row.ProtectedClientSecret.Should().Be(before);
        services.GetRequiredService<ExternalProviderRegistry>().Find("entra")!.ClientSecret.Should().Be(Secret);
    }

    [Fact]
    public async Task Updating_with_a_new_secret_replaces_it_and_unknown_providers_are_not_found()
    {
        await using var scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ExternalProviderStore>();
        _ = await store.CreateAsync(Valid(), Ct);

        (await store.UpdateAsync("entra", Valid(secret: "another-secret-9"), Ct)).Succeeded.Should().BeTrue();
        services.GetRequiredService<ExternalProviderRegistry>().Find("entra")!.ClientSecret.Should().Be("another-secret-9");

        var missing = await store.UpdateAsync("nope", Valid("nope"), Ct);
        missing.Outcome.Should().Be(AccountOutcome.NotFound);
    }

    [Fact]
    public async Task Deleting_removes_the_provider_its_scheme_state_and_mappings()
    {
        await using var scope = services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ExternalProviderStore>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _ = await store.CreateAsync(Valid(), Ct);
        db.ExternalProviderStates.Add(new ExternalProviderState { Provider = "entra", Enabled = true });
        db.ExternalGroupMappings.Add(new ExternalGroupMapping { Id = Guid.NewGuid(), Provider = "entra", ExternalGroup = "g1", AndorGroup = IdentityGroups.Users });
        await db.SaveChangesAsync(Ct);

        var result = await store.DeleteAsync("entra", Ct);

        result.Succeeded.Should().BeTrue(string.Join(",", result.Errors));
        (await db.ExternalProviderDefinitions.AnyAsync(Ct)).Should().BeFalse();
        (await db.ExternalProviderStates.AnyAsync(Ct)).Should().BeFalse();
        (await db.ExternalGroupMappings.AnyAsync(Ct)).Should().BeFalse();
        (await services.GetRequiredService<IAuthenticationSchemeProvider>().GetSchemeAsync("External.entra")).Should().BeNull();
        services.GetRequiredService<ExternalProviderRegistry>().Find("entra").Should().BeNull();
    }

    [Fact]
    public async Task A_provider_whose_secret_cannot_be_decrypted_is_skipped_on_refresh()
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.ExternalProviderDefinitions.Add(new ExternalProviderDefinition
        {
            Key = "broken",
            Name = "Broken",
            Authority = "https://idp.example.test",
            ClientId = "client",
            ProtectedClientSecret = "not-protected-data",
            GroupClaim = "groups",
        });
        await db.SaveChangesAsync(Ct);

        await services.GetRequiredService<ExternalProviderRegistry>().RefreshAsync(Ct);

        services.GetRequiredService<ExternalProviderRegistry>().Find("broken").Should().BeNull();
        (await services.GetRequiredService<IAuthenticationSchemeProvider>().GetSchemeAsync("External.broken")).Should().BeNull();
    }

    [Fact]
    public void Authorities_pointing_at_internal_metadata_endpoints_are_invalid()
    {
        var provider = new ExternalProviderConfiguration("k", "n", "https://[fe80::1]/", "c", "s", "groups");

        ExternalProviders.Problems(provider).Should().Contain(AccountErrors.InvalidProviderAuthority);
    }
}
