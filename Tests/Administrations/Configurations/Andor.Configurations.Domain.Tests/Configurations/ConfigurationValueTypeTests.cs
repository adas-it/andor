using Andor.Configurations.Domain.Errors;
using Andor.Configurations.Domain.ValueObjects;
using Andor.Domain.Common.ValuesObjects;
using Andor.TestsUtil;

namespace Andor.Configurations.Domain.Tests.Configurations;

public class ConfigurationValueTypeTests
{
    [Theory]
    [InlineData(1, "42")]
    [InlineData(2, "anything")]
    [InlineData(3, "https://example.com/path")]
    [InlineData(4, "{\"a\":1,\"b\":[1,\"x\",true]}")]
    public async Task NewAsync_WithValueMatchingType_ShouldSucceed(int valueTypeKey, string value)
    {
        var (result, configuration) = await ConfigurationFixture.CreateValidConfigurationAsync(
            value: value, valueType: ConfigurationValueType.FromKey(valueTypeKey));

        Assert.True(result.IsSuccess);
        Assert.Equal(valueTypeKey, configuration!.ValueType.Key);
    }

    [Theory]
    [InlineData(1, "4.2", 2_015)]
    [InlineData(3, "ftp://example.com", 2_016)]
    [InlineData(3, "not a url", 2_016)]
    [InlineData(4, "{not json", 2_017)]
    [InlineData(4, "[1,2]", 2_018)]
    [InlineData(4, "{\"a\":[{\"b\":1}]}", 2_019)]
    public async Task NewAsync_WithValueNotMatchingType_ShouldFailEvenWhenSkippingValidations(
        int valueTypeKey, string value, int expectedCode)
    {
        var (result, _) = await ConfigurationFixture.CreateValidConfigurationAsync(
            value: value, valueType: ConfigurationValueType.FromKey(valueTypeKey), skipValidations: true);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(DomainErrorCode.New(expectedCode)));
    }

    [Fact]
    public async Task NewAsync_ShouldSetHideAndAuditFields()
    {
        var userId = Guid.NewGuid();

        var (_, configuration) = await ConfigurationFixture.CreateValidConfigurationAsync(hide: true, userId: userId);

        Assert.True(configuration!.Hide);
        Assert.Equal(userId, configuration.CreatedBy);
        Assert.Equal(userId, configuration.UpdatedBy);
        Assert.NotEqual(default, configuration.CreatedAt);
    }

    [Fact]
    public async Task UpdateAsync_WithNullHide_ShouldKeepHideAndTouchAudit()
    {
        var validator = ConfigurationFixture.CreateDefaultValidator();
        var (_, configuration) = await ConfigurationFixture.CreateValidConfigurationAsync(validator, hide: true,
            startDate: DateTime.UtcNow.AddDays(1));
        var editor = Guid.NewGuid();

        var result = await configuration!.UpdateAsync(configuration.Value, GeneralFixture.GetValidDescription(),
            configuration.StartDate, null, null, editor, validator.Object, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(configuration.Hide);
        Assert.Equal(editor, configuration.UpdatedBy);
    }

    [Fact]
    public async Task UpdateAsync_WithValueNotMatchingType_ShouldFail()
    {
        var validator = ConfigurationFixture.CreateDefaultValidator();
        var (_, configuration) = await ConfigurationFixture.CreateValidConfigurationAsync(validator, value: "10",
            valueType: ConfigurationValueType.Int, startDate: DateTime.UtcNow.AddDays(1));

        var result = await configuration!.UpdateAsync("ten", GeneralFixture.GetValidDescription(),
            configuration.StartDate, null, null, Guid.NewGuid(), validator.Object, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Errors, e => e.Error.Equals(ConfigurationsErrorCodes.InvalidInt));
        Assert.Equal("10", configuration.Value.Value);
    }
}
