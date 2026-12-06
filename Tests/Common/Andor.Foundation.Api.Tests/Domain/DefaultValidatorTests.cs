using System.Reflection;
using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.SeedWork;
using Andor.Foundation.Domain.ValuesObjects;

namespace Andor.Foundation.Api.Tests.Domain;

public class DefaultValidatorTests
{
    private sealed class Sample : Entity<SampleId>;

    private sealed class ProbeValidator : DefaultValidator<Sample, SampleId>
    {
        public static List<Notification> Add(Notification? notification)
        {
            List<Notification> list = [];
            AddNotification(notification, list);
            return list;
        }
    }

    [Fact]
    public async Task ValidateCreationAsync_WithAValidEntity_ReportsNothing()
    {
        var notifications = await new DefaultValidator<Sample, SampleId>()
            .ValidateCreationAsync(new Sample(), TestContext.Current.CancellationToken);

        notifications.Should().BeEmpty();
    }

    [Fact]
    public async Task ValidateCreationAsync_WithACancelledToken_Throws()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var act = () => new DefaultValidator<Sample, SampleId>().ValidateCreationAsync(new Sample(), cancelled.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData(true, false, "entity")]
    [InlineData(false, true, "notifications")]
    public void DefaultValidations_RejectMissingArguments(bool withoutEntity, bool withoutList, string parameter)
    {
        var method = typeof(DefaultValidator<Sample, SampleId>)
            .GetMethod("DefaultValidationsAsync", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("DefaultValidationsAsync not found");
        object?[] arguments =
        [
            withoutEntity ? null : new Sample(),
            withoutList ? null : new List<Notification>(),
            TestContext.Current.CancellationToken,
        ];

        var act = () => method.Invoke(new DefaultValidator<Sample, SampleId>(), arguments);

        act.Should().Throw<TargetInvocationException>()
            .WithInnerException<ArgumentNullException>().Which.ParamName.Should().Be(parameter);
    }

    [Fact]
    public void AddNotification_AddsOnlyRealNotifications()
    {
        var note = new Notification("f", "m", CommonErrorCodes.Validation);

        ProbeValidator.Add(note).Should().ContainSingle().Which.Should().BeSameAs(note);
        ProbeValidator.Add(null).Should().BeEmpty();
    }
}
