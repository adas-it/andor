using Andor.Assets.Application;
using Andor.Assets.Contracts;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Assets.ComponentTests.Application;

public sealed class HandleAreaResultTests
{
    [Fact]
    public async Task HandleResultConfiguration_WithUnmappedDomainError_AddsOneGenericError()
    {
        var domain = DomainResult.Failure([new Notification("Name", "invalid", CommonErrorCodes.Validation)]);
        var notifier = ApplicationResult<AreaOutput>.Success();

        await HandleAreaResult.HandleResultConfiguration(domain, notifier);

        notifier.IsFailure.Should().BeTrue();
        notifier.Errors.Should().ContainSingle();
    }

    [Fact]
    public async Task HandleResultConfiguration_WithSuccessfulResult_LeavesTheNotifierUntouched()
    {
        var notifier = ApplicationResult<AreaOutput>.Success();

        await HandleAreaResult.HandleResultConfiguration(DomainResult.Success(), notifier);

        notifier.IsSuccess.Should().BeTrue();
        notifier.Errors.Should().BeEmpty();
    }
}
