using Andor.Identity.RestApi.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;

namespace Andor.Identity.Tests;

/// <summary>Per-IP limit of the first-password endpoint, and its local e2e exemption (work item #105).</summary>
public class InitialPasswordRateLimitTests
{
    private static int Granted(bool testSupport, int attempts)
    {
        var partition = InitialPasswordRateLimits.IpPartition("127.0.0.1", testSupport);
        using var limiter = partition.Factory(partition.PartitionKey);
        var granted = 0;
        for (var i = 0; i < attempts; i++)
        {
            using var lease = limiter.AttemptAcquire();
            if (lease.IsAcquired) granted++;
        }

        return granted;
    }

    [Fact]
    public void Limits_each_client_ip_to_ten_attempts_per_window()
    {
        Granted(testSupport: false, attempts: 15).Should().Be(InitialPasswordRateLimits.PermitLimit);
    }

    [Fact]
    public void Lifts_the_ip_limit_when_test_support_is_on()
    {
        Granted(testSupport: true, attempts: 50).Should().Be(50);
    }

    [Fact]
    public void Partitions_by_client_ip_and_falls_back_when_unknown()
    {
        InitialPasswordRateLimits.IpPartition("10.0.0.1", testSupport: false).PartitionKey.Should().Be("10.0.0.1");
        InitialPasswordRateLimits.IpPartition(null, testSupport: false).PartitionKey.Should().Be("unknown");
    }

    [Theory]
    [InlineData("true", "Development")]
    [InlineData("true", "Production")]
    [InlineData("false", "Development")]
    public void Registers_the_ip_policy_and_the_user_limiter(string testSupport, string environmentName)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["TestSupport:Enabled"] = testSupport })
            .Build();
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(e => e.EnvironmentName).Returns(environmentName);
        using var provider = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton(environment.Object)
            .AddInitialPasswordRateLimits()
            .BuildServiceProvider();

        provider.GetRequiredService<IOptions<RateLimiterOptions>>().Value.RejectionStatusCode
            .Should().Be(StatusCodes.Status429TooManyRequests);
        provider.GetRequiredService<InitialPasswordUserLimiter>().Should().NotBeNull();
    }

    [Fact]
    public void Keeps_the_per_user_limit_when_test_support_is_on()
    {
        using var userLimiter = new InitialPasswordUserLimiter();
        var userId = Guid.NewGuid();
        var granted = Enumerable.Range(0, 15).Count(_ =>
        {
            using var lease = userLimiter.Acquire(userId);
            return lease.IsAcquired;
        });

        granted.Should().Be(InitialPasswordRateLimits.PermitLimit);
    }
}
