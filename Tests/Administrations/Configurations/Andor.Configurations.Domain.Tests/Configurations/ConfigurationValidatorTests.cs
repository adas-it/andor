using Andor.Configurations.Domain.Errors;
using Andor.Configurations.Domain.Repositories;
using Andor.Configurations.Domain.ValueObjects;
using Andor.Foundation.Domain.ValuesObjects;
using Moq;

namespace Andor.Configurations.Domain.Tests.Configurations;

public class ConfigurationValidatorTests
{
    private readonly Mock<ICommandsConfigurationRepository> _repository = new();

    private void ExistingWithSameName(params Configuration[] configurations)
        => _repository
            .Setup(r => r.GetByNameAndStatesAsync(It.IsAny<Name>(), It.IsAny<ConfigurationState[]>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(configurations.ToList());

    private static async Task<Configuration> BuildAsync(DateTime start, DateTime? expire,
        ConfigurationValueType? valueType = null)
    {
        var (_, configuration) = await ConfigurationFixture.CreateValidConfigurationAsync(name: "feature-flag",
            value: "1", startDate: start, expireDate: expire, valueType: valueType ?? ConfigurationValueType.String);
        return configuration!;
    }

    [Fact]
    public async Task ValidateCreation_WhenPeriodOverlapsExisting_ShouldReturnOverlapError()
    {
        var now = DateTime.UtcNow;
        ExistingWithSameName(await BuildAsync(now.AddDays(1), now.AddDays(10)));
        var candidate = await BuildAsync(now.AddDays(5), null);

        var notifications = await new ConfigurationValidator(_repository.Object)
            .ValidateCreationAsync(candidate, CancellationToken.None);

        Assert.Contains(notifications,
            n => n.Error.Equals(ConfigurationsErrorCodes.ThereWillCurrentConfigurationStartDate));
    }

    [Fact]
    public async Task ValidateCreation_WhenPeriodsAreAdjacent_ShouldNotReturnOverlapError()
    {
        var now = DateTime.UtcNow;
        ExistingWithSameName(await BuildAsync(now.AddDays(1), now.AddDays(10)));
        var candidate = await BuildAsync(now.AddDays(10), null);

        var notifications = await new ConfigurationValidator(_repository.Object)
            .ValidateCreationAsync(candidate, CancellationToken.None);

        Assert.Empty(notifications);
    }

    [Fact]
    public async Task ValidateCreation_WhenSameNameHasDifferentValueType_ShouldReturnMismatch()
    {
        var now = DateTime.UtcNow;
        ExistingWithSameName(await BuildAsync(now.AddDays(1), now.AddDays(2), ConfigurationValueType.Int));
        var candidate = await BuildAsync(now.AddDays(5), null, ConfigurationValueType.String);

        var notifications = await new ConfigurationValidator(_repository.Object)
            .ValidateCreationAsync(candidate, CancellationToken.None);

        Assert.Contains(notifications, n => n.Error.Equals(ConfigurationsErrorCodes.ValueTypeMismatch));
    }
}
