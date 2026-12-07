using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Andor.ConfigVault.Application;
using Andor.ConfigVault.Binder;
using Andor.ConfigVault.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Andor.ConfigVault.Tests.Application;

/// <summary>#296: warnings before secrets, tokens and the vault certificate expire.</summary>
public sealed class VaultExpiryAlertServiceTests : IDisposable
{
    private readonly FakeRepository _repository = new();
    private readonly FakeProtector _protector = new();
    private readonly FakeNotifier _notifier = new();
    private readonly X509Certificate2 _certificate = Certificate();

    public void Dispose() => _certificate.Dispose();

    private static X509Certificate2 Certificate()
    {
        using var key = RSA.Create(2048);
        return new CertificateRequest("CN=vault", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }

    private VaultExpiryAlertService Service()
        => new(_repository, _protector, _notifier, _certificate, new FixedTime(VaultFixture.Now));

    private void Add(string name, string value, DateTime? expiresAt = null)
    {
        var secret = VaultFixture.Secret(name);
        var versionId = Guid.NewGuid();
        _repository.Versions.Add(secret.SetValue(versionId, _protector.Protect(secret.Id, versionId, value),
            VaultFixture.Admin, VaultFixture.Now, expiresAt));
        _repository.Secrets.Add(secret);
    }

    private void Configure()
    {
        Add(VaultExpiryAlertService.EmailSecret, "ops@example.com");
        Add(VaultExpiryAlertService.QueueSecret, "Endpoint=sb://example/;SharedAccessKey=x");
    }

    [Fact]
    public async Task EachStepIsReportedOnce()
    {
        Configure();
        Add("users-database", "Server=x", VaultFixture.Now.AddDays(20));
        _repository.Credentials.Add(VaultFixture.Credential("users", VaultFixture.Now.AddDays(3)));
        _repository.Credentials.Add(VaultFixture.Credential("identity", VaultFixture.Now.AddDays(200)));

        (await Service().RunAsync(CancellationToken.None)).Should().Be(2);
        (await Service().RunAsync(CancellationToken.None)).Should().Be(0);

        var (email, items) = _notifier.Sent.Should().ContainSingle().Subject;
        email.Should().Be("ops@example.com");
        items.Should().Contain("Secret users-database").And.Contain("Token of service users").And.NotContain("identity");
    }

    [Fact]
    public async Task WithoutAnAddress_NothingIsSent()
    {
        Add("users-database", "Server=x", VaultFixture.Now.AddDays(1));

        (await Service().RunAsync(CancellationToken.None)).Should().Be(0);

        _notifier.Sent.Should().BeEmpty();
    }

    [Fact]
    public void TheRequestCarriesTheList()
    {
        var request = VaultExpiryNotifier.Request("ops@example.com", "a\nb");

        request.Type.Should().Be("secret_expiry");
        request.Values!["<items>"].Should().Be("a\nb");
    }

    [Fact]
    public async Task TheWorkerKeepsLookingAfterAFailure()
    {
        Configure();
        Add("users-database", "Server=x", VaultFixture.Now.AddDays(1));
        _notifier.Failures = 1;
        await using var services = new ServiceCollection().AddScoped(_ => Service()).BuildServiceProvider();
        using var worker = new VaultExpiryAlertWorker(services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<VaultExpiryAlertWorker>.Instance)
        {
            FirstDelay = TimeSpan.Zero,
            Interval = TimeSpan.FromMilliseconds(10),
        };

        await worker.StartAsync(TestContext.Current.CancellationToken);
        for (var i = 0; i < 500 && _notifier.Sent.Count == 0; i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        await worker.StopAsync(TestContext.Current.CancellationToken);

        _notifier.Sent.Should().ContainSingle();
    }

    [Fact]
    public async Task SendingStopsWhenCancelled()
    {
        var notifier = new VaultExpiryNotifier(new ConfigurationBuilder().Build());
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var send = () => notifier.SendAsync("Endpoint=sb://example.invalid/;SharedAccessKeyName=a;SharedAccessKey=eA==",
            "ops@example.com", "x", cancelled.Token);

        await send.Should().ThrowAsync<OperationCanceledException>();
    }

    private sealed class FakeNotifier : IVaultExpiryNotifier
    {
        public List<(string Email, string Items)> Sent { get; } = [];

        public int Failures { get; set; }

        public Task SendAsync(string connectionString, string email, string items, CancellationToken cancellationToken)
        {
            if (Failures-- > 0)
                throw new InvalidOperationException("queue unavailable");

            Sent.Add((email, items));
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTime(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
    }
}
