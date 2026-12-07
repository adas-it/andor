using System.Net;
using Andor.Identity.RestApi.Controllers;

namespace Andor.Identity.Tests;

public class SignInRateLimitTests
{
    private static int Granted(string? clientIp, bool testSupport)
    {
        using var limiter = System.Threading.RateLimiting.PartitionedRateLimiter.Create<string, string>(
            _ => SignInRateLimits.IpPartition(clientIp, testSupport));
        return Enumerable.Range(0, SignInRateLimits.PermitLimit + 5).Count(_ => limiter.AttemptAcquire("x").IsAcquired);
    }

    [Fact]
    public void A_client_address_gets_a_window_of_attempts()
        => Granted("203.0.113.7", testSupport: false).Should().Be(SignInRateLimits.PermitLimit);

    [Theory]
    [InlineData(null, false)]
    [InlineData("203.0.113.7", true)]
    public void In_process_hosts_and_test_runs_are_not_limited(string? clientIp, bool testSupport)
        => Granted(clientIp, testSupport).Should().Be(SignInRateLimits.PermitLimit + 5);
}
