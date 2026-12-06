using Andor.Subscriptions.Domain.Plans;

namespace Andor.Subscriptions.Domain.Tests;

public class EntitlementSettingDescribeTests
{
    [Fact]
    public void Describe_AnEnabledFeature_IsOn() => Assert.Equal("on", EntitlementSetting.Feature(true).Describe());

    [Fact]
    public void Describe_ADisabledFeature_IsOff() => Assert.Equal("off", EntitlementSetting.Feature(false).Describe());

    [Fact]
    public void Describe_ALimit_IsItsNumber() => Assert.Equal("1000", EntitlementSetting.Limited(1_000).Describe());

    [Fact]
    public void Describe_AnUnlimitedLimit_IsUnlimitedEvenWithAStoredValue() => Assert.Equal("unlimited", EntitlementSetting.NoLimit(50).Describe());
}
