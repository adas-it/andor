using Moq;
using Andor.Foundation.Domain;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Infrastructure.Tests;

public class EntityValidationTests
{
    public readonly record struct SampleId(Guid Value) : IId<SampleId>
    {
        public static SampleId Empty => new(Guid.Empty);
        public static SampleId New() => new(Guid.NewGuid());
        public static SampleId Load(Guid value) => new(value);
    }

    public sealed class Sample : Entity<SampleId>
    {
        public DomainResult Check() => Validate();

        public Task<DomainResult> CheckAsync(IDefaultValidator<Sample, SampleId> validator)
            => ValidateAsync(validator, CancellationToken.None);
    }

    [Fact]
    public void Validate_WithAnId_ShouldSucceed()
        => new Sample().Check().IsSuccess.Should().BeTrue();

    [Fact]
    public async Task ValidateAsync_WithAnIdAndNoNotifications_ShouldSucceed()
    {
        var validator = new Mock<IDefaultValidator<Sample, SampleId>>();
        validator.Setup(v => v.ValidateCreationAsync(It.IsAny<Sample>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var result = await new Sample().CheckAsync(validator.Object);

        result.IsSuccess.Should().BeTrue();
    }
}
