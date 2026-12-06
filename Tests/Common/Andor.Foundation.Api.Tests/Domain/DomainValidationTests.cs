using Andor.Domain.Common.ValuesObjects;
using Andor.Foundation.Domain.Validation;

namespace Andor.Foundation.Api.Tests.Domain;

public class DomainValidationTests
{
    [Fact]
    public void NotNull_WithAnObject_ReturnsNothing()
    {
        object target = new();

        target.NotNull().Should().BeNull();
    }

    [Fact]
    public void NotNull_WithNull_NamesTheArgumentExpression()
    {
        object? target = null;

        var notification = target.NotNull();

        Assert.NotNull(notification);
        notification.FieldName.Should().Be("target");
        notification.Message.Should().Be("The field target is required.");
        notification.Error.Should().Be(CommonErrorCodes.Validation);
    }

    [Fact]
    public void NotNull_WithAnEmptyGuid_Fails()
    {
        var emptyId = Guid.Empty;

        var notification = emptyId.NotNull();

        Assert.NotNull(notification);
        notification.FieldName.Should().Be("emptyId");
        Guid.NewGuid().NotNull().Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NotNullOrEmptyOrWhiteSpace_WithBlankText_Fails(string? text)
    {
        var notification = text.NotNullOrEmptyOrWhiteSpace();

        Assert.NotNull(notification);
        notification.FieldName.Should().Be("text");
    }

    [Fact]
    public void NotNullOrEmptyOrWhiteSpace_WithText_ReturnsNothing()
    {
        "abc".NotNullOrEmptyOrWhiteSpace().Should().BeNull();
    }

    [Fact]
    public void NotDefaultDateTime_WithTheDefaultValue_Fails()
    {
        var date = default(DateTime);

        var notification = date.NotDefaultDateTime();

        Assert.NotNull(notification);
        notification.Message.Should().Be("The date field date has to have valid data.");
    }

    [Fact]
    public void NotDefaultDateTime_WithARealDate_ReturnsNothing()
    {
        new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc).NotDefaultDateTime().Should().BeNull();
    }

    [Fact]
    public void NotDefaultDateTime_Nullable_FailsOnlyForTheDefaultValue()
    {
        DateTime? none = null;
        DateTime? zero = default(DateTime);
        DateTime? real = new DateTime(2024, 5, 1, 0, 0, 0, DateTimeKind.Utc);

        none.NotDefaultDateTime().Should().BeNull();
        zero.NotDefaultDateTime().Should().NotBeNull();
        real.NotDefaultDateTime().Should().BeNull();
    }

    [Theory]
    [InlineData("ab", false)]
    [InlineData("abc", true)]
    [InlineData("abcdef", true)]
    [InlineData("abcdefg", false)]
    public void BetweenLength_ChecksTheInclusiveBounds(string text, bool isValid)
    {
        var notification = text.BetweenLength(3, 6);

        if (isValid)
        {
            notification.Should().BeNull();
        }
        else
        {
            Assert.NotNull(notification);
            notification.Message.Should().Be("The field text has to have length between 3 and 6.");
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void BetweenLength_WithNoText_IsNotChecked(string? text)
    {
        text.BetweenLength(3, 6).Should().BeNull();
    }

    [Fact]
    public void ValidUrl_AcceptsAbsoluteUrlsAndEmptyText()
    {
        "https://example.com/path".ValidUrl().Should().BeNull();
        string.Empty.ValidUrl().Should().BeNull();
    }

    [Fact]
    public void ValidUrl_RejectsText_ThatIsNotAnAbsoluteUrl()
    {
        var link = "not a url";

        var notification = link.ValidUrl();

        Assert.NotNull(notification);
        notification.Message.Should().Be("The field link has to have a valid Url.");
    }
}
