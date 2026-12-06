using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Api.Tests.Domain;

public class DomainResultTests
{
    private static Notification Note(string field) => new(field, $"{field} message", CommonErrorCodes.Validation);

    [Fact]
    public void Empty_IsASuccessWithoutNotifications()
    {
        var result = DomainResult.Empty;

        result.IsSuccess.Should().BeTrue();
        result.IsFailure.Should().BeFalse();
        result.Errors.Should().BeEmpty();
        result.Warnings.Should().BeEmpty();
        result.Infos.Should().BeEmpty();
    }

    [Fact]
    public void Success_KeepsWarningsAndInfos()
    {
        var result = DomainResult.Success([Note("warn")], [Note("info")]);

        result.IsSuccess.Should().BeTrue();
        result.Warnings.Should().ContainSingle().Which.FieldName.Should().Be("warn");
        result.Infos.Should().ContainSingle().Which.FieldName.Should().Be("info");
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Failure_WithErrors_IsAFailureAndKeepsEverything()
    {
        var result = DomainResult.Failure([Note("error")], [Note("warn")], [Note("info")]);

        result.IsFailure.Should().BeTrue();
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().ContainSingle().Which.FieldName.Should().Be("error");
        result.Warnings.Should().ContainSingle().Which.FieldName.Should().Be("warn");
        result.Infos.Should().ContainSingle().Which.FieldName.Should().Be("info");
    }

    [Fact]
    public void Failure_WithoutErrors_ReportsSuccess()
    {
        var result = DomainResult.Failure();

        result.IsSuccess.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void Errors_ReturnsASnapshotThatLaterChangesToTheSourceDoNotAffect()
    {
        List<Notification> source = [Note("first")];
        var result = DomainResult.Failure(source);

        var snapshot = result.Errors;
        source.Add(Note("second"));

        snapshot.Should().ContainSingle();
        result.Errors.Should().HaveCount(2);
    }
}
