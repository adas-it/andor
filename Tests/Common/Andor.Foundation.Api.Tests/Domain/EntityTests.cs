using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.Validation;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Api.Tests.Domain;

public class EntityTests
{
    private sealed class Sample : Entity<SampleId>
    {
        public IReadOnlyCollection<Notification> Errors => Notifications;
        public IReadOnlyCollection<Notification> Warns => Warnings;
        public IReadOnlyCollection<Notification> Infos => Information;

        public void Fail(string field, string message) => AddNotification(field, message, CommonErrorCodes.Validation);
        public void FailWith(Notification? notification) => AddNotification(notification);
        public void FailAll(List<Notification> notifications) => AddNotification(notifications);
        public void Warn(string field, string message) => AddWarning(field, message, CommonErrorCodes.General);
        public void WarnWith(Notification? notification) => AddWarning(notification);
        public void Inform(string field, string message) => AddInformation(field, message, CommonErrorCodes.General);
        public void InformWith(Notification? notification) => AddInformation(notification);
        public DomainResult Check() => Validate();

        public Task<DomainResult> CheckWith<TOther>(IDefaultValidator<TOther, SampleId> validator, CancellationToken cancellationToken)
            where TOther : Entity<SampleId>
            => ValidateAsync(validator, cancellationToken);
    }

    private sealed class Other : Entity<SampleId>;

    private sealed class FixedValidator(params Notification[] notifications) : IDefaultValidator<Sample, SampleId>
    {
        public Task<List<Notification>> ValidateCreationAsync(Sample entity, CancellationToken cancellationToken)
            => Task.FromResult(notifications.ToList());
    }

    private sealed class OtherValidator : IDefaultValidator<Other, SampleId>
    {
        public Task<List<Notification>> ValidateCreationAsync(Other entity, CancellationToken cancellationToken)
            => Task.FromResult(new List<Notification>());
    }

    private static Notification Note(string field) => new(field, $"{field} broke", CommonErrorCodes.Validation);

    [Fact]
    public void NewEntity_GetsAFreshNonEmptyId()
    {
        var first = new Sample();
        var second = new Sample();

        first.Id.Value.Should().NotBeEmpty();
        first.Id.Should().NotBe(second.Id);
    }

    [Fact]
    public void AddNotification_AcceptsFieldMessageAndCode_OrANotification_AndIgnoresNull()
    {
        var entity = new Sample();

        entity.Fail("Name", "required");
        entity.FailWith(Note("Other"));
        entity.FailWith(null);
        entity.FailAll([Note("a"), Note("b")]);

        entity.Errors.Select(e => e.FieldName).Should().Equal("Name", "Other", "a", "b");
    }

    [Fact]
    public void AddWarning_AndAddInformation_KeepTheirOwnLists()
    {
        var entity = new Sample();

        entity.Warn("w1", "careful");
        entity.WarnWith(Note("w2"));
        entity.WarnWith(null);
        entity.Inform("i1", "fyi");
        entity.InformWith(Note("i2"));
        entity.InformWith(null);

        entity.Warns.Select(n => n.FieldName).Should().Equal("w1", "w2");
        entity.Infos.Select(n => n.FieldName).Should().Equal("i1", "i2");
        entity.Errors.Should().BeEmpty();
    }

    [Fact]
    public void ResetNotifications_ForgetsErrorsWarningsAndInformation()
    {
        var entity = new Sample();
        entity.Fail("f", "m");
        entity.Warn("w", "m");
        entity.Inform("i", "m");

        entity.ResetNotifications();

        entity.Errors.Should().BeEmpty();
        entity.Warns.Should().BeEmpty();
        entity.Infos.Should().BeEmpty();
    }

    [Fact]
    public void Validate_WithoutNotifications_SucceedsAndCarriesTheWarnings()
    {
        var entity = new Sample();
        entity.Warn("w", "careful");

        var result = entity.Check();

        result.IsSuccess.Should().BeTrue();
        result.Warnings.Should().ContainSingle().Which.FieldName.Should().Be("w");
    }

    [Fact]
    public void Validate_WithNotifications_FailsWithThem()
    {
        var entity = new Sample();
        entity.Fail("Name", "required");

        var result = entity.Check();

        result.IsFailure.Should().BeTrue();
        result.Errors.Should().ContainSingle().Which.FieldName.Should().Be("Name");
    }

    [Fact]
    public async Task ValidateAsync_WhenTheValidatorFindsNothing_Succeeds()
    {
        var entity = new Sample();
        entity.Warn("w", "careful");

        var result = await entity.CheckWith(new FixedValidator(), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        result.Warnings.Should().ContainSingle();
    }

    [Fact]
    public async Task ValidateAsync_WhenTheValidatorReportsProblems_FailsAndKeepsThemOnTheEntity()
    {
        var entity = new Sample();

        var result = await entity.CheckWith(new FixedValidator(Note("x"), Note("y")), TestContext.Current.CancellationToken);

        result.IsFailure.Should().BeTrue();
        result.Errors.Select(e => e.FieldName).Should().Equal("x", "y");
        entity.Errors.Should().HaveCount(2);
    }

    [Fact]
    public async Task ValidateAsync_WithAValidatorForAnotherEntityType_Throws()
    {
        var entity = new Sample();

        var act = () => entity.CheckWith(new OtherValidator(), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Other*");
    }

    [Fact]
    public async Task ValidateAsync_WithACancelledToken_Throws()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var act = () => new Sample().CheckWith(new FixedValidator(), cancelled.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
