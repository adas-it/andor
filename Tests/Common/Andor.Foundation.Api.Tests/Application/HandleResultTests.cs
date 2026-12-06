using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Application;
using Andor.Foundation.Contracts.Results;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Api.Tests.Application;

public class HandleResultTests
{
    private sealed record Payload;

    private static readonly DomainErrorCode Mapped = DomainErrorCode.New(2_001);
    private static readonly DomainErrorCode Unmapped = DomainErrorCode.New(2_999);

    private static Dictionary<DomainErrorCode, ErrorModel> Mapping()
        => new() { [Mapped] = new ErrorModel(20_001, "mapped error") };

    private static IEnumerable<ErrorModel> Everything(ApplicationResult<Payload> notifier)
        => notifier.Errors.Concat(notifier.Warnings).Concat(notifier.Infos);

    [Fact]
    public async Task Handle_MappedDomainError_BecomesTheMappedErrorWithTheDomainMessageAsInnerMessage()
    {
        var result = DomainResult.Failure([new Notification("Name", "Name is required", Mapped)]);
        var notifier = ApplicationResult<Payload>.Success();

        await HandleResult.Handle(result, notifier, Mapping());

        var error = notifier.Errors.Should().ContainSingle().Subject;
        error.Code.Value.Should().Be(20_001);
        error.Message.Should().Be("mapped error");
        error.InnerMessage.Should().Be("Name is required");
    }

    [Fact]
    public async Task Handle_UnmappedDomainError_BecomesTheGenericError()
    {
        var result = DomainResult.Failure([new Notification("Name", "broken", Unmapped)]);
        var notifier = ApplicationResult<Payload>.Success();

        await HandleResult.Handle(result, notifier, Mapping());

        notifier.Errors.Should().ContainSingle().Which.Code.Value.Should().Be(10_000);
    }

    [Fact]
    public async Task Handle_MappedWarning_ReachesTheNotifierWithTheMappedCode()
    {
        var result = DomainResult.Success([new Notification("Name", "careful", Mapped)]);
        var notifier = ApplicationResult<Payload>.Success();

        await HandleResult.Handle(result, notifier, Mapping());

        Everything(notifier).Should().ContainSingle().Which.Code.Value.Should().Be(20_001);
    }

    [Fact]
    public async Task Handle_UnmappedWarning_ReachesTheNotifierAsTheGenericError()
    {
        var result = DomainResult.Success([new Notification("Name", "careful", Unmapped)]);
        var notifier = ApplicationResult<Payload>.Success();

        await HandleResult.Handle(result, notifier, Mapping());

        Everything(notifier).Should().ContainSingle().Which.Code.Value.Should().Be(10_000);
    }

    [Fact]
    public async Task Handle_CleanResult_LeavesTheNotifierUntouched()
    {
        var notifier = ApplicationResult<Payload>.Success();

        await HandleResult.Handle(DomainResult.Empty, notifier, Mapping());

        Everything(notifier).Should().BeEmpty();
        notifier.IsSuccess.Should().BeTrue();
    }
}
